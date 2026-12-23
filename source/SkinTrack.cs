using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Following the real mesh, exactly, in the same frame:
//  - where every skin point is right now: its bones as posed this frame (springs, the hand's bend...), times what
//    Customize+ & co did to each bone after us (measured last frame: the bone as we left it vs as it's drawn);
//  - the penis: every skin point knows how far along the shaft it is (from the rest pose), so the cross-section at
//    the hand is simply the points that far along - their middle, direction and thickness, as they are now;
//  - breasts / butt: the hand sticks to the skin points it landed on (they move, it moves with them - no jumping);
//  - the palm: its skin's depth below the palm bones is measured once from your hand's mesh.
public sealed partial class Plugin {
    private int renderFrame;

    // ---------------------------------------------------------------- what Customize+ & co do after us

    // (scale x turn x place, put together directly: the same numbers as the three multiplied, without the two products.
    // Anything in it not a number or endless: multiplied, as ever - that spreads it over the matrix the way it always did)
    private static Matrix4x4 ToMatrix(Vector3 at, Quaternion turn, Vector3 scale) {
        var m = Matrix4x4.CreateFromQuaternion(turn);
        if(!float.IsFinite(at.X + at.Y + at.Z + scale.X + scale.Y + scale.Z + m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33))
            return Matrix4x4.CreateScale(scale) * m * Matrix4x4.CreateTranslation(at);
        m.M11 *= scale.X; m.M12 *= scale.X; m.M13 *= scale.X;
        m.M21 *= scale.Y; m.M22 *= scale.Y; m.M23 *= scale.Y;
        m.M31 *= scale.Z; m.M32 *= scale.Z; m.M33 *= scale.Z;
        m.M41 = at.X; m.M42 = at.Y; m.M43 = at.Z;
        return m;
    }

    /// <summary>Bone update (end): the bones as we leave them, to compare with how they're drawn.</summary>
    private unsafe void RecordPre(nint actor) {
        var pose = Pose(actor, out _);
        if(pose == null) return;
        var model = pose->GetSyncedPoseModelSpace();
        if(model == null) return;
        var body = BodyFor(actor);
        var pre = body.PreTurns.Next(model->Length);
        for(var i = 0; i < pre.Length; i++) {
            var t = (*model)[i];
            pre[i] = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
        }
        body.PreSkeleton = (nint)pose->Skeleton;
        body.Pre = pre;
    }

    private const float LocalDeltaEase = 0.25f;   // (each frame's measure of Customize+'s turns: this much of the new one)
    // (UpdateDelta's own, UI thread only: each bone's turn and place before / after, and their undoing)
    private Matrix4x4[] rigidPre = Array.Empty<Matrix4x4>(), rigidPost = Array.Empty<Matrix4x4>(),
        rigidPreUndo = Array.Empty<Matrix4x4>(), rigidPostUndo = Array.Empty<Matrix4x4>();
    private bool[] rigidOk = Array.Empty<bool>();

    /// <summary>UI thread: each bone's change from how we left it to how it's drawn (Customize+ scaling and the like).</summary>
    private unsafe void UpdateDelta(nint actor) {
        var body = BodyFor(actor);
        var pre = body.Pre;
        var pose = Pose(actor, out _);
        if(pre == null || pose == null || body.PreSkeleton != (nint)pose->Skeleton) { body.Delta = null; return; }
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
        var delta = body.DeltaTurns.Next(pre.Length);
        var posts = body.PostTurns.Next(pre.Length);
        for(var i = 0; i < pre.Length; i++) {
            var t = (*model)[i];
            var post = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
            posts[i] = post;
            delta[i] = Matrix4x4.Invert(pre[i], out var undo) ? undo * post : Matrix4x4.Identity;
            if(!float.IsFinite(delta[i].M11) || !float.IsFinite(delta[i].M41)) delta[i] = Matrix4x4.Identity;
        }
        // per bone, against its parent: what Customize+ does to the bone itself (a rotation on the upper arm, say) -
        // the same whatever the pose, unlike the change in model space (which carries everything above it)
        var parents = pose->Skeleton->ParentIndices;
        var local = body.LocalTurns.Next(pre.Length);
        // (turns and shifts only: Customize+'s sizes don't carry to a bone's children - unless propagated, and then
        // they show up as moved children - so with sizes left in, a child against a stretched parent comes out skewed.
        // Each bone's, and their undoing, worked out once: a parent's were worked out again for each of its children)
        if(rigidPre.Length < pre.Length) {
            rigidPre = new Matrix4x4[pre.Length]; rigidPost = new Matrix4x4[pre.Length];
            rigidPreUndo = new Matrix4x4[pre.Length]; rigidPostUndo = new Matrix4x4[pre.Length];
            rigidOk = new bool[pre.Length];
        }
        for(var i = 0; i < pre.Length; i++) {
            rigidPre[i] = Rigid(pre[i]);
            rigidPost[i] = Rigid(posts[i]);
            rigidOk[i] = Matrix4x4.Invert(rigidPre[i], out rigidPreUndo[i]) & Matrix4x4.Invert(rigidPost[i], out rigidPostUndo[i]);
        }
        for(var i = 0; i < pre.Length; i++) {
            local[i] = Matrix4x4.Identity;
            int parent = i < parents.Length ? parents[i] : -1;
            if(parent < 0 || parent >= pre.Length || !rigidOk[parent]) continue;
            var localPre = rigidPre[i] * rigidPreUndo[parent];
            var localPost = rigidPost[i] * rigidPostUndo[parent];
            if(!Matrix4x4.Invert(localPre, out var localPreUndo)) continue;
            var d = localPost * localPreUndo;
            if(float.IsFinite(d.M11) && float.IsFinite(d.M41)) local[i] = d;
        }
        // (eased too: undoing Customize+ by what was measured, and measuring what that gives, went back and forth every
        // frame - each frame's undo set the next frame's measure off the other way. Every posed finger shook a little)
        var oldLocal = body.LocalDelta;
        if(oldLocal != null && oldLocal.Length == local.Length)
            for(var i = 0; i < local.Length; i++) local[i] = Matrix4x4.Lerp(oldLocal[i], local[i], LocalDeltaEase);
        body.LocalDelta = local;
        body.Post = posts;
        body.LegPostFrame = body.LegPreFrame;
        // eased a little (it's measured on last frame's pose: no jitter from frame to frame)
        var old = body.Delta;
        if(old != null && old.Length == delta.Length)
            for(var i = 0; i < delta.Length; i++) delta[i] = Matrix4x4.Lerp(old[i], delta[i], 0.5f);
        body.Delta = delta;
    }

    /// <summary>Cancels Customize+'s turns on an arm (each bone's own, carried down the chain) - only its turns: its
    /// sizes and shifts stay (a bigger arm / hand stays bigger, as in your profile). Each bone under
    /// <paramref name="root"/> is set so that, once Customize+ is applied on top, it's drawn turned just as posed.
    /// The hand as wanted (before this) comes back in <paramref name="wantedHand"/>, to measure where it's drawn.
    /// <paramref name="share"/>: how much of them - an arm only part of the way into a pose still has the rest of them on it,
    /// or it'd jump by them as it's taken up and let go of. False if Customize+'s changes aren't measured yet.</summary>
    private unsafe bool CancelAfterUs(Body record, Body body, hkaPose* pose, int root, int handRoot, out Matrix4x4 wantedHand, bool fingers = true, float share = 1) {
        wantedHand = Matrix4x4.Identity;
        var local = record.LocalDelta;
        if(local == null || root < 0 || share <= .001f) return false;
        var parents = pose->Skeleton->ParentIndices;
        var tree = Subtree(body, pose, root);
        // (by the bone's index; rigid: its turn and place only, and that undone - once a bone, its children all want it)
        if(cancelRound.Length < local.Length) {
            cancelRound = new int[local.Length]; cancelWanted = new Matrix4x4[local.Length]; cancelWritten = new Matrix4x4[local.Length];
            cancelRigid = new Matrix4x4[local.Length]; cancelUndo = new Matrix4x4[local.Length]; cancelUndoOk = new bool[local.Length];
        }
        var round = ++cancelRounds;
        foreach(var index in tree) {
            if(index >= local.Length) return false;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            cancelRound[index] = round;
            cancelWanted[index] = ToMatrix(ToVector(bone->Translation), new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W), ToVector(bone->Scale));
            cancelRigid[index] = Rigid(cancelWanted[index]);
            cancelUndoOk[index] = Matrix4x4.Invert(cancelRigid[index], out cancelUndo[index]);
        }
        if(handRoot >= 0 && handRoot < local.Length && cancelRound[handRoot] == round) wantedHand = cancelWanted[handRoot];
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
        var sets = cancelSets;
        sets.Clear();
        foreach(var index in tree) {
            int parent = parents[index];
            Matrix4x4 parentUndo, parentSet;
            bool undoOk;
            if(parent >= 0 && parent < local.Length && cancelRound[parent] == round) { parentUndo = cancelUndo[parent]; undoOk = cancelUndoOk[parent]; parentSet = cancelWritten[parent]; }
            else {
                var p = BoneAt(pose, parent, hkaPose.PropagateOrNot.DontPropagate);
                if(p == null) return false;
                parentSet = ToMatrix(ToVector(p->Translation), Quaternion.Normalize(new Quaternion(p->Rotation.X, p->Rotation.Y, p->Rotation.Z, p->Rotation.W)), Vector3.One);
                undoOk = Matrix4x4.Invert(parentSet, out parentUndo);
            }
            var own = fingerBones != null && fingerBones.Contains(index) ? Matrix4x4.Identity : local[index];
            if(share < .999f) own = ToMatrix(own.Translation * share, Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, RigidTurn(own), share)), Vector3.One);
            if(!Matrix4x4.Invert(own, out var undo) || !undoOk) return false;
            var set = undo * cancelRigid[index] * parentUndo * parentSet;
            var turn = RigidTurn(set);
            var at = set.Translation;
            if(!float.IsFinite(at.X) || !float.IsFinite(turn.W)) return false;
            cancelWritten[index] = ToMatrix(at, turn, Vector3.One);
            var w = cancelWanted[index];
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

    // (CancelAfterUs' own, bone update only)
    private int cancelRounds;
    private int[] cancelRound = Array.Empty<int>();
    private Matrix4x4[] cancelWanted = Array.Empty<Matrix4x4>(), cancelWritten = Array.Empty<Matrix4x4>(), cancelRigid = Array.Empty<Matrix4x4>(), cancelUndo = Array.Empty<Matrix4x4>();
    private bool[] cancelUndoOk = Array.Empty<bool>();
    private readonly List<(int Index, Vector3 At, Quaternion Turn, Vector3 Scale)> cancelSets = new();

    /// <summary>A bone's turn and place only (its size taken out).</summary>
    private static Matrix4x4 Rigid(Matrix4x4 m) => ToMatrix(m.Translation, RigidTurn(m), Vector3.One);

    private static Quaternion RigidTurn(Matrix4x4 m) {
        var x = SafeNormal(new Vector3(m.M11, m.M12, m.M13), Vector3.UnitX);
        var y = SafeNormal(new Vector3(m.M21, m.M22, m.M23), Vector3.UnitY);
        var z = SafeNormal(new Vector3(m.M31, m.M32, m.M33), Vector3.UnitZ);
        var r = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
    }

    /// <summary>Where a bone was drawn last frame (after Customize+ & co), model space; false if not measured.</summary>
    private static bool DrawnNow(Body record, int index, out Matrix4x4 drawn) {
        drawn = Matrix4x4.Identity;
        var posts = record.Post;
        if(posts == null || index < 0 || index >= posts.Length) return false;
        drawn = posts[index];
        return true;
    }

    private static bool Close(Matrix4x4 a, Matrix4x4 b) {
        const float e = 1e-3f;
        return MathF.Abs(a.M11 - b.M11) < e && MathF.Abs(a.M12 - b.M12) < e && MathF.Abs(a.M13 - b.M13) < e &&
               MathF.Abs(a.M21 - b.M21) < e && MathF.Abs(a.M22 - b.M22) < e && MathF.Abs(a.M23 - b.M23) < e &&
               MathF.Abs(a.M31 - b.M31) < e && MathF.Abs(a.M32 - b.M32) < e && MathF.Abs(a.M33 - b.M33) < e;
    }

    private static Matrix4x4 DeltaOf(Body body, int index) {
        var delta = body.Delta;
        return delta != null && index >= 0 && index < delta.Length ? delta[index] : Matrix4x4.Identity;
    }

    // ---------------------------------------------------------------- skin points right now (bone update)

    /// <summary>A skin bone's rest-to-drawn-now transform (cached per frame).</summary>
    private unsafe bool SkinBoneNow(Body body, hkaPose* pose, SkinCloud cloud, int slot, out Matrix4x4 m) {
        m = Matrix4x4.Identity;
        if(cloud.FrameStamp.Length != cloud.BoneNames.Count) {
            cloud.FrameStamp = new int[cloud.BoneNames.Count];
            cloud.FrameMats = new Matrix4x4[cloud.BoneNames.Count];
            cloud.FrameOk = new bool[cloud.BoneNames.Count];
            cloud.RestUndo = new Matrix4x4[cloud.BoneNames.Count];
            for(var b = 0; b < cloud.BoneNames.Count; b++) {
                cloud.FrameStamp[b] = -1;
                cloud.RestUndo[b] = cloud.Rest.TryGetValue(cloud.BoneNames[b], out var rest) &&
                    Matrix4x4.Invert(ToMatrix(rest.At, rest.Turn, rest.Scale), out var undo) ? undo : Matrix4x4.Identity;
            }
        }
        if(cloud.FrameStamp[slot] == renderFrame) { m = CrouchShownBone(body, pose, cloud, slot, cloud.FrameMats[slot]); return cloud.FrameOk[slot]; }
        cloud.FrameStamp[slot] = renderFrame;
        cloud.FrameOk[slot] = false;
        var index = SkinBonePlace(body, pose, cloud, slot);
        var inBody = index >= 0;
        var bonePose = pose;
        // (not in the body's skeleton: the ears' / tail's, in the others)
        if(!inBody && (!CachedAnyBone(body.Actor, cloud.BoneNames[slot], out bonePose, out index) || bonePose == null)) return false;
        // (only read when in sync - this is asked from the UI too, see Read)
        hkQsTransformf boneNow;
        // (posed by a kiss - crouched to reach, or a stance held after it: that's done after the hands in the frame, so
        // the bones now are still without it - a grab on them went where they'd be standing. Taken as drawn last frame)
        var drawn = body.Drawn;
        if(inBody && cloud.ClimaxPosedFrame != renderFrame && (body.KissPosedFrame >= renderFrame - 2 || !OnBoneThread && PhoneDrawn(body.Actor)) && drawn != null && index < drawn.Length) {
            boneNow = drawn[index];
            var was = ToMatrix(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
            m = cloud.RestUndo[slot] * was;
            cloud.FrameMats[slot] = m;
            cloud.FrameOk[slot] = true;
            return true;
        }
        if(bonePose->ModelInSync == 0 || !PeekModel(bonePose, index, out boneNow)) {
            var bone = BoneAt(bonePose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            boneNow = *bone;
        }
        var now = ToMatrix(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
        m = cloud.RestUndo[slot] * now * (inBody ? DeltaOf(body, index) : Matrix4x4.Identity);
        cloud.FrameMats[slot] = m;
        if(!inBody) m = cloud.FrameMats[slot] = m * PhoneHungShift(body.Actor, bonePose);
        cloud.FrameOk[slot] = true;
        m = CrouchShownBone(body, pose, cloud, slot, m);
        return true;
    }

    /// <summary>(Off the bone update) a bone of another of their skeletons - the hair's, the face's - moved as the crouch
    /// moved their head (a tail's: their hips): the body's are taken as drawn already (body.Drawn), these were standing.
    /// Not kept in the frame's record - the bone update reads them as they are.</summary>
    private unsafe Matrix4x4 CrouchShownBone(Body body, hkaPose* pose, SkinCloud cloud, int slot, Matrix4x4 m) {
        if(OnBoneThread || !crouchShift.TryGetValue(body.Actor, out var s) || renderFrame - s.Frame > 3) return m;
        var name = cloud.BoneNames[slot];
        if(BoneIndex(body, pose, name) >= 0) return m;   // (the body's own: as drawn already)
        var part = name.Contains("sippo", StringComparison.Ordinal) ? CrouchShiftHips : CrouchShiftHead;
        var before = s.Before[part];
        var after = s.After[part];
        var turn = Quaternion.Normalize(Q(after.Rotation) * Quaternion.Conjugate(Q(before.Rotation)));
        var shift = Matrix4x4.CreateTranslation(-V(before.Translation)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(V(after.Translation));
        var moved = m * shift;
        return float.IsFinite(moved.M41 + moved.M42 + moved.M43) ? moved : m;
    }

    /// <summary>Where a skin point is drawn right now, and its facing (its character's model space).</summary>
    private unsafe bool SkinPointNow(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v, out Vector3 at, out Vector3 normal) {
        at = default; normal = default;
        var sum = Vector3.Zero;
        var facing = Vector3.Zero;
        var total = 0f;
        for(var k = 0; k < v.Bones.Length; k++) {
            var slot = v.Bones[k];
            Matrix4x4 m;
            // Only the bone hook uses the cached matrix unchanged. UI reads still need CrouchShownBone.
            if(OnBoneThread && cloud.FrameStamp.Length == cloud.BoneNames.Count && cloud.FrameStamp[slot] == renderFrame) {
                if(!cloud.FrameOk[slot]) continue;
                m = cloud.FrameMats[slot];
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

    // a skin's points all in a row, and what a hand landing on them asks of each, told once: reading thousands of them, every new spot a
    // hand slid to and some every frame, was mostly waiting for each point's own little arrays and its bone's name looked up
    private sealed class SkinFlat {
        public readonly BoundPoints Points;                                    // (their bones: into SkinCloud.BoneNames)
        public readonly Vector3[] Normal;
        public readonly (ZoneKind Kind, sbyte Arm, bool ArmEnd, bool OnTail)[] Is;   // (ArmOrHandSide; the tail itself, where it comes out)
        public readonly int[] Piece, Cube, CubeSeen;                           // (each one's SurfaceCube of its piece; when that was last taken: SurfaceNear)
        public readonly int Pieces;                                            // (how many: Piece is 0 up to that)
        public int Taking;
        public readonly int[] Trunk;                                           // (what your outline's read from: ArmOutline.cs)
        public readonly int[] Torso;                                           // (...and your torso, the breasts with it: ReadTorsoBones)
        public readonly (int Point, sbyte Leg)[] Round;                        // (...and BodyRoundNow's, ReachRound.cs: which leg bar's - a foot's -1, none OffLeg)
        public readonly (int Point, float T)[][] Shaft;                        // (...by penis chain: its own, and how far along it each is - PenisRing)
        public readonly Dictionary<(int Approach, bool Other, int Side), (TouchPreset? Shape, sbyte Side, bool Known)[]> Shapes = new();   // (each one's hand shape, as asked for: PresetWayAround)
        public const sbyte OffLeg = -2;

        public SkinFlat(SkinCloud cloud) {
            var all = cloud.Vertices;
            Points = BoundPoints.Of(all.ConvertAll(v => (v.Rest, v.Bones, v.Weights)));
            Normal = new Vector3[all.Count];
            Is = new (ZoneKind, sbyte, bool, bool)[all.Count];
            (Piece, Cube) = (new int[all.Count], new int[all.Count]);
            var cubes = new Dictionary<(long, int), int>();
            var pieces = new Dictionary<int, int>();
            var trunk = new List<int>();
            var torso = new List<int>();
            var round = new List<(int, sbyte)>();
            var chains = new List<List<(int, float)>>();
            for(var i = 0; i < all.Count; i++) {
                var v = all[i];
                var arm = ArmOrHandSide(v.PartBone);
                Normal[i] = v.RestNormal;
                if(v.Kind is ZoneKind.Body or ZoneKind.Breasts) torso.Add(i);
                while(chains.Count <= v.Chain) chains.Add(new());
                if(v.Chain >= 0) chains[v.Chain].Add((i, v.T));
                if(!pieces.TryGetValue(v.Model, out Piece[i])) pieces[v.Model] = Piece[i] = pieces.Count;
                Is[i] = (v.Kind, (sbyte)arm, v.ArmEnd, v.TwoSided && v.PartBone.StartsWith("n_sippo", StringComparison.Ordinal));
                var cube = (GridKey((int)MathF.Floor(v.Rest.X / SurfaceCube), (int)MathF.Floor(v.Rest.Y / SurfaceCube), (int)MathF.Floor(v.Rest.Z / SurfaceCube)), v.Model);
                if(!cubes.TryGetValue(cube, out Cube[i])) cubes[cube] = Cube[i] = cubes.Count;
                // (not the arms, the tail or the ears, nor hair that hangs off your head: long hair down your back read as your back
                // 22 cm further out, and a hand goes under it anyway)
                if(v.TwoSided || arm >= 0 || v.PartBone.Contains("sippo", StringComparison.Ordinal) || v.PartBone.Contains("mimi", StringComparison.Ordinal) ||
                   (v.Area == TouchArea.Hair && v.PartBone != "j_kao")) continue;
                bool shaft = v.Kind is ZoneKind.Penis or ZoneKind.Balls, leg = v.PartBone.StartsWith("j_asi_", StringComparison.Ordinal);
                if(i % 3 == 0) round.Add((i, leg && !shaft ? (sbyte)LegBar(v.PartBone) : OffLeg));   // (a third of the points will do)
                if(!leg && !shaft) trunk.Add(i);                                                     // (your legs: bars of their own)
            }
            CubeSeen = new int[cubes.Count];
            Pieces = pieces.Count;
            (Trunk, Torso, Round) = (trunk.ToArray(), torso.ToArray(), round.ToArray());
            Shaft = chains.ConvertAll(c => c.ToArray()).ToArray();
        }
    }

    private static SkinFlat RowOf(SkinCloud cloud) => cloud.Row ??= new SkinFlat(cloud);

    /// <summary>SkinPointNow's spot, of a point by its place - in the bone update.</summary>
    private unsafe bool RowAt(Body body, hkaPose* pose, SkinCloud cloud, SkinFlat row, int i, out Vector3 at) {
        at = default;
        var points = row.Points;
        Vector4 sum = default;
        var rest = points.Rest[i];
        var total = 0f;
        var end = points.From[i + 1];
        for(var k = points.From[i]; k < end; k++) {
            var bone = points.Bones[k];
            if((uint)bone >= (uint)cloud.FrameStamp.Length || cloud.FrameStamp[bone] != renderFrame) SkinBoneNow(body, pose, cloud, bone, out _);
            if(!cloud.FrameOk[bone]) continue;
            var weight = points.Weights[k];
            sum += Moved(rest, ref cloud.FrameMats[bone]) * weight;
            total += weight;
        }
        if(total < 0.01f) return false;
        at = (sum / total).AsVector3();
        return true;
    }

    /// <summary>...and its facing: after RowAt, that reads its bones.</summary>
    private static Vector3 RowFacing(SkinCloud cloud, SkinFlat row, int i) {
        var points = row.Points;
        Vector4 sum = default;
        var normal = row.Normal[i];
        var end = points.From[i + 1];
        for(var k = points.From[i]; k < end; k++) {
            var bone = points.Bones[k];
            if(cloud.FrameOk[bone]) sum += TurnedBy(normal, ref cloud.FrameMats[bone]) * points.Weights[k];
        }
        var facing = sum.AsVector3();
        return facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.Zero;
    }

    /// <summary>The skin point nearest another (at rest) that can be read right now and a hand can rest on - within 15 cm.</summary>
    private unsafe bool NearestReadable(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex of, out Vector3 at, out float restOff) {
        at = default;
        restOff = 0.15f * 0.15f;
        var found = false;
        foreach(var v in cloud.Vertices) {
            if(v == of || (v.ArmEnd && !of.ArmEnd) || ArmApart(v, of) || !(ZoneDef.Touchable(v.Kind) || (ZoneDef.GlidesOver(v.Kind) && ZoneDef.GlidesOver(of.Kind)))) continue;
            var d = Vector3.DistanceSquared(v.Rest, of.Rest);
            if(d >= restOff || !SkinPointNow(body, pose, cloud, v, out var there, out var facing) || facing == Vector3.Zero) continue;
            restOff = d;
            at = there;
            found = true;
        }
        restOff = MathF.Sqrt(restOff);
        return found;
    }

    // ---------------------------------------------------------------- the penis's cross-section at the hand

    /// <summary>The shaft where the hand is, from the skin points that far along it (as drawn now, its character's
    /// model space): the middle, which way it runs, and how thick it is there.</summary>
    private unsafe bool PenisRing(HandHold hold, SkinCloud cloud, out Vector3 centre, out Vector3 axis, out float radius) {
        centre = axis = default; radius = 0;
        var chain = hold.ChainIndex;
        if(chain < 0 || chain >= cloud.ChainLength.Length || cloud.ChainLength[chain] <= 0) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        // each point counts by how near it is to that spot along the shaft (fading out over the band) - so sliding along
        // it, points fade in and out instead of popping: no jumps
        var band = 0.02f / cloud.ChainLength[chain];
        var row = RowOf(cloud);
        var points = chain < row.Shaft.Length ? row.Shaft[chain] : Array.Empty<(int Point, float T)>();
        bool Ring(float t, out Vector3 middle, List<(Vector3 At, float Weight)>? keep) {
            middle = Vector3.Zero;
            var total = 0f;
            var n = 0;
            foreach(var (i, along) in points) {
                var near = 1 - MathF.Abs(along - t) / band;
                if(near <= 0) continue;
                if(!RowAt(body, pose, cloud, row, i, out var at)) continue;
                var w = near * near;
                middle += at * w;
                total += w;
                keep?.Add((at, w));
                n++;
            }
            if(n < 6 || total <= 0) return false;
            middle /= total;
            return true;
        }
        ringScratch.Clear();
        var t0 = hold.GripT;
        if(!Ring(t0, out centre, ringScratch)) return false;
        // its direction: from a bit before to a bit after (the shaft can be bent)
        var (back, ahead) = (Math.Max(t0 - 0.08f, 0.02f), t0 + 0.08f);
        if(Ring(back, out var behind, null) && Ring(ahead, out var before, null) && Vector3.DistanceSquared(behind, before) > 1e-8f)
            axis = Vector3.Normalize(before - behind);
        else if(Ring(back, out behind, null) && Vector3.DistanceSquared(behind, centre) > 1e-8f) axis = Vector3.Normalize(centre - behind);
        else return false;
        float sum = 0, weights = 0;
        foreach(var (p, w) in ringScratch) {
            var off = p - centre;
            sum += (off - axis * Vector3.Dot(off, axis)).Length() * w;
            weights += w;
        }
        radius = sum / weights;
        return radius > 0.002f;
    }

    private readonly List<(Vector3 At, float Weight)> ringScratch = new();
    private const float LocalReach = 0.06f;   // the skin round a point that tells its outside

    // ---------------------------------------------------------------- breasts / butt: stuck to the skin it landed on

    // Scratch for sequential hand landings in the bone hook. Only the final
    // anchor and contact arrays escape to HandHold.
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> landingPoints = new();
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> landingInner = new(12);
    private float[] sortBy = Array.Empty<float>();   // (SortBy's)
    private int[] sortAt = Array.Empty<int>();

    /// <summary>The places 0 to <paramref name="count"/>, sorted by what's been put in sortBy for each.</summary>
    private ReadOnlySpan<int> SortBy(int count) {
        for(var k = 0; k < count; k++) sortAt[k] = k;
        Array.Sort(sortBy, sortAt, 0, count);
        return sortAt.AsSpan(0, count);
    }
    private void SortRoom(int count) { if(sortBy.Length < count) (sortBy, sortAt) = (new float[count * 2], new int[count * 2]); }
    private float[] landingDistances = Array.Empty<float>();

    // Keep the entire order for the 450-point finger sample, including points beyond the anchor.
    private void SortLandingPoints(Vector3 spot) {
        var points = CollectionsMarshal.AsSpan(landingPoints);
        if(landingDistances.Length < points.Length) landingDistances = new float[landingPoints.Capacity];
        var distances = landingDistances.AsSpan(0, points.Length);
        for(var i = 0; i < points.Length; i++) distances[i] = Vector3.DistanceSquared(points[i].At, spot);
        distances.Sort(points);
    }

    // Both preview hands see the same target pose during one ApplyHandSet.
    // Preserve the unsorted points: each hand still sorts around its own spot.
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> previewLandingPoints = new();
    private SkinCloud? previewLandingCloud;
    private ZoneKind previewLandingKind;
    private Vector3 previewLandingSum;
    private readonly List<int> landingNear = new();
    private readonly Dictionary<string, Vector3?> landingBones = new();
    private int[] landingByVertex = Array.Empty<int>();

    // A bit per sorted point in each axis bin. Adjacent bins overlap by one
    // cell, so a query needs only three masks. Wrapping can add candidates
    // but the exact distance test still decides which points contribute.
    private const int LandingBins = 32;
    private ulong[] landingMasks = Array.Empty<ulong>();
    private int landingWords;
    private Vector3 landingSum;

    // 1/16 m is just wider than LocalReach, so no neighbour is over one cell away.
    private const float LandingScale = 16f;
    private static int LandingBin(float value) => (int)MathF.Floor(value * LandingScale) & (LandingBins - 1);

    private void BuildLandingMasks() {
        landingWords = 0;
        if(landingPoints.Count < 256) return;
        // A compact patch can occupy only adjacent bins, making every point
        // a candidate. The original linear scan is faster in that case.
        var min = landingPoints[0].At;
        var max = min;
        foreach(var point in landingPoints) {
            var at = point.At;
            if(!(Vector3.Abs(at).LengthSquared() < 1e12f)) return;
            min = Vector3.Min(min, at);
            max = Vector3.Max(max, at);
        }
        // The bounding box diagonal bounds every pairwise distance. If the
        // entire patch fits, each query has the same sum in the same order.
        if(Vector3.DistanceSquared(min, max) <= LocalReach * LocalReach) {
            landingSum = Vector3.Zero;
            foreach(var point in landingPoints) landingSum += point.At;
            landingWords = -1;
            return;
        }
        var span = (max - min) * LandingScale;
        if(MathF.Max(span.X, MathF.Max(span.Y, span.Z)) <= 1f) return;
        var words = (landingPoints.Count + 63) / 64;
        var length = 3 * LandingBins * words;
        if(landingMasks.Length < length) landingMasks = new ulong[length];
        else Array.Clear(landingMasks, 0, length);
        for(var i = 0; i < landingPoints.Count; i++) {
            var at = landingPoints[i].At;
            var bit = 1UL << (i & 63);
            for(var axis = 0; axis < 3; axis++) {
                var cell = LandingBin(at[axis]);
                var offset = axis * LandingBins * words + (i >> 6);
                for(var d = -1; d <= 1; d++)
                    landingMasks[offset + ((cell + d) & (LandingBins - 1)) * words] |= bit;
            }
        }
        landingWords = words;
    }

    private int LandingNeighbours(Vector3 at, out Vector3 around) {
        around = Vector3.Zero;
        var count = 0;
        var words = landingWords;
        if(words < 0) {
            around = landingSum;
            return landingPoints.Count;
        }
        if(words == 0) {
            foreach(var q in landingPoints) {
                if(Vector3.DistanceSquared(q.At, at) > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
            }
            return count;
        }
        var x = LandingBin(at.X) * words;
        var y = (LandingBins + LandingBin(at.Y)) * words;
        var z = (2 * LandingBins + LandingBin(at.Z)) * words;
        for(var w = 0; w < words; w++) {
            var bits = landingMasks[x + w] & landingMasks[y + w] & landingMasks[z + w];
            // Low bits first preserves the original floating-point summation order.
            while(bits != 0) {
                var q = landingPoints[(w << 6) + BitOperations.TrailingZeroCount(bits)];
                bits &= bits - 1;
                if(Vector3.DistanceSquared(q.At, at) > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
            }
        }
        return count;
    }

    private const float LandingReach = 0.35f;   // (m: a hand resting anywhere lands on skin this near its spot)
    private byte[] landingPatches = Array.Empty<byte>();   // (this landing's patches: 0 not asked yet, 1 may be near, 2 too far)

    /// <summary>Whether none of a patch's skin can be within a landing's reach of the spot. A skin point is a mix of where
    /// each of its bones takes it, so it's always inside the box round where all of them take the patch: only skin that
    /// would be dropped anyway is left out.</summary>
    private unsafe bool PatchTooFar(Body body, hkaPose* pose, SkinCloud cloud, int patch, Vector3 spot) {
        ref var known = ref landingPatches[patch];
        if(known != 0) return known == 2;
        known = 1;
        var (middle, half, bones) = cloud.PatchBoxes[patch];
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach(var slot in bones) {
            if(!SkinBoneNow(body, pose, cloud, slot, out var m)) continue;   // (not there: it moves no skin either)
            var at = Vector3.Transform(middle, m);
            var size = Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * half.X + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * half.Y +
                Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * half.Z;
            if(!float.IsFinite(at.X + at.Y + at.Z + size.X + size.Y + size.Z)) return false;
            low = Vector3.Min(low, at - size);
            high = Vector3.Max(high, at + size);
        }
        // (a millimetre over, for rounding)
        if(Vector3.DistanceSquared(Vector3.Clamp(spot, low, high), spot) <= (LandingReach + 0.001f) * (LandingReach + 0.001f)) return false;
        known = 2;
        return true;
    }

    /// <summary>Picks the skin points the hand lands on (the dozen nearest the grip's spot) and the skin around them
    /// (for the fingers). Spots in the target's model space.</summary>
    private unsafe bool AnchorHand(HandHold hold, SkinCloud cloud, ZoneKind kind, Vector3 spot) {
        if(handsCheapNow) return false;   // (a pair's hand some way off: on its spot, not stuck to the skin's own points)
        using var timing = Time("hands: landing on skin");
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        var also = kind == ZoneKind.Butt ? ZoneKind.Thighs : kind;
        var touch = kind == ZoneKind.Skin;   // resting anywhere: any touchable skin, near the spot
        // (a breast, the butt: more skin like the rest on yourself; on someone else once a hand's slid onto one)
        var glides = touch && !LalaGuard(hold.Actor) && (hold.OwnBody || (hold.ClickedCloud == cloud && OnGlided(hold)));
        var on = hold.OwnBody && hold.ClickedCloud == cloud && hold.SpotVertex >= 0 && hold.SpotVertex < cloud.Vertices.Count ? cloud.Vertices[hold.SpotVertex] : null;
        var points = landingPoints;
        points.Clear();
        var part = Time("landing: skin now");
        var middle = Vector3.Zero;
        var pairedPreview = hold.PreviewStep > 0 && handPreviewPose != null && !touch &&
            previewAttempt[0] != null && previewAttempt[1] != null;
        if(pairedPreview && previewLandingCloud == cloud && previewLandingKind == kind) {
            points.AddRange(previewLandingPoints);
            middle = previewLandingSum;
        } else {
            var row = RowOf(cloud);
            var onSide = on == null ? int.MinValue : ArmOrHandSide(on.PartBone);
            // (resting anywhere: whole patches of skin too far from the spot aren't worked out - the skin not cut into
            // patches yet: all of it)
            var patches = touch && cloud.Patches != null ? cloud.PatchBoxes.Length : 0;
            if(landingPatches.Length < patches) landingPatches = new byte[patches];
            Array.Clear(landingPatches, 0, patches);
            for(var i = 0; i < row.Is.Length; i++) {
                ref readonly var v = ref row.Is[i];
                if(touch ? !(ZoneDef.Touchable(v.Kind) || (glides && ZoneDef.GlidesOver(v.Kind))) : v.Kind != kind && v.Kind != also) continue;
                // (on your own body: not the touching arm's own skin - it's right by the hand, but not what it rests on. Nor an arm's end: ArmApart)
                if(touch && ((hold.OwnBody && v.Arm == hold.Side) || (v.ArmEnd && v.Arm != onSide))) continue;
                if(glides && v.OnTail) continue;
                if(patches > 0 && cloud.Vertices[i].MainBone is var patch && patch >= 0 && patch < patches && PatchTooFar(body, pose, cloud, patch, spot)) continue;
                if(!RowAt(body, pose, cloud, row, i, out var at) || (touch && Vector3.DistanceSquared(at, spot) > LandingReach * LandingReach)) continue;
                var normal = RowFacing(cloud, row, i);
                if(normal == Vector3.Zero) continue;
                points.Add((i, at, normal));
                middle += at;
            }
            if(pairedPreview) {
                previewLandingPoints.Clear();
                previewLandingPoints.AddRange(points);
                previewLandingSum = middle;
                previewLandingKind = kind;
                previewLandingCloud = cloud;
            }
        }
        part.Dispose();
        if(points.Count < 12) return false;
        middle /= points.Count;
        part = Time("landing: sort");
        SortLandingPoints(spot);
        part.Dispose();
        if(!touch) using(Time("landing: index")) BuildLandingMasks();   // (LandingNeighbours is only asked for a part)
        part = Time("landing: edges, near");
        // the deadzone: not on the part's very edge (the skin round a point there is all to one side - which way is
        // out can't be told, the palm would flip) - the hand lands on the nearest skin a little way in from it
        bool Edge(Vector3 at, Vector3 normal) {
            var count = LandingNeighbours(at, out var around);
            if(count < 6) return true;
            var off = around / count - at;
            var n = SafeNormal(normal, Vector3.UnitZ);
            off -= n * Vector3.Dot(off, n);   // (along the skin only - a bulge's own curve doesn't count)
            return off.Length() > LocalReach * 0.3f;
        }
        // (nearest first: the first 12 off the edge are all that's used - checked in order, stopping there, not every
        // point against every other: that was millions of checks each time a hand landed - every frame, dragging one)
        var inner = points;
        if(!touch) {
            var clear = landingInner;
            clear.Clear();
            foreach(var p in points) {
                if(Edge(p.At, p.Normal)) continue;
                clear.Add(p);
                if(clear.Count >= 12) break;
            }
            if(clear.Count >= 12) inner = clear;
        }
        var anchor = new int[12];
        var anchorAt = Vector3.Zero;
        for(var k = 0; k < anchor.Length; k++) { anchor[k] = inner[k].Index; anchorAt += inner[k].At; }
        anchorAt /= anchor.Length;
        // the skin round it, for the fingers to touch
        var near = landingNear;
        near.Clear();
        var reach = 0.16f * 0.16f;
        if(surfaceOn && touch && hold.OwnBody) SurfaceNear(body, pose, cloud, points, anchorAt, near, glides);   // (SkinSurface.cs: all of it near enough, what's worn over it counted)
        else {
        foreach(var p in points) if(Vector3.DistanceSquared(p.At, anchorAt) < reach) near.Add(p.Index);
        if(near.Count > 450) {
            var step = near.Count / 450f;
            var kept = 0;
            for(var f = 0f; f < near.Count; f += step) near[kept++] = near[(int)f];
            near.RemoveRange(kept, near.Count - kept);
        }
        }
        // each point's outside (its facing's sign): away from the bone inside it where that's clear, else its own normal
        // (one guess for the whole part goes wrong on its far sides)
        // Only indices from this landing's points are queried.
        if(landingByVertex.Length < cloud.Vertices.Count) landingByVertex = new int[cloud.Vertices.Count];
        for(var i = 0; i < points.Count; i++) landingByVertex[points[i].Index] = i;
        // (a breast / cheek: away from its own bone inside it, where that's clear - right to its edges; resting anywhere:
        // only the head has one, the head bone - the face's own little bones sit just under its skin, the limbs' at
        // their joints)
        var boneAt = landingBones;
        boneAt.Clear();
        Vector3? BoneOf(int index) {
            var name = cloud.Vertices[index].PartBone;
            if(touch) name = HeadBone(name) ? "j_kao" : string.Empty;
            if(string.IsNullOrEmpty(name)) return null;
            if(boneAt.TryGetValue(name, out var known)) return known;
            Vector3? found = Read(pose, BoneIndex(body, pose, name), out var b, out _) ? b : null;
            boneAt[name] = found;
            return found;
        }
        // (a hand resting on plain skin: which way is out by the bone inside it - away from the line of the bone the skin
        // follows most (it to the bone it hangs on: the spine, an arm, a thigh). The middle of the skin round a point says
        // it wrong in a hollow - the small of the back, by the collarbone, the neck: there the palm landed facing away)
        var lineOf = new Dictionary<int, (Vector3 A, Vector3 B)?>();
        (Vector3 A, Vector3 B)? BoneLine(int index) {
            var v = cloud.Vertices[index];
            var most = -1;
            for(var k = 0; k < v.Bones.Length; k++) if(most < 0 || v.Weights[k] > v.Weights[most]) most = k;
            if(most < 0 || v.Bones[most] < 0 || v.Bones[most] >= cloud.BoneNames.Count) return null;
            var id = v.Bones[most];
            if(lineOf.TryGetValue(id, out var known)) return known;
            (Vector3, Vector3)? line = null;
            var bone = BoneIndex(body, pose, cloud.BoneNames[id]);
            if(bone >= 0 && Read(pose, bone, out var a, out _)) {
                int parent = bone < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[bone] : -1;
                line = parent >= 0 && Read(pose, parent, out var b, out _) ? (a, b) : (a, a);
            }
            lineOf[id] = line;
            return line;
        }
        float SignOf(int index) {
            var (_, at, normal) = points[landingByVertex[index]];
            if(touch) {
                // (your own skin, and anyone's breasts and butt: as the model has it. By the bone, one point in ten of a butt was inside
                // out - its bone's near the skin - and one in three round the root of a tail: the hand turned over there. Not a top's
                // with an inside to it: as many of those face in as out)
                if(cloud.Vertices[index] is { TwoSided: false, Lined: false } plain && ((surfaceOn && hold.OwnBody) || ZoneDef.GlidesOver(plain.Kind))) return 1;
                if(BoneLine(index) is { } line && normal.LengthSquared() > 1e-8f) {
                    var along = line.B - line.A;
                    var t = along.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(at - line.A, along) / along.LengthSquared(), 0f, 1f) : 0f;
                    var away = at - (line.A + along * t);
                    if(away.LengthSquared() > 1e-6f) {
                        var lean = Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(away));
                        if(MathF.Abs(lean) > 0.2f) return lean < 0 ? -1 : 1;
                    }
                }
                return 1;   // (not clear by the bone: the skin's own facing, as the model has it)
            }
            if(BoneOf(index) is { } inside) {
                var away = at - inside;
                if(away.LengthSquared() > 1e-8f && normal.LengthSquared() > 1e-8f) {
                    var lean = Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(away));
                    if(MathF.Abs(lean) > 0.25f) return lean < 0 ? -1 : 1;
                }
            }
            // else its own normal (the game lights it by it): the skin round it says "in" for every hollow - round the
            // eyes, by the nose, between the breasts - and turned the hand over there. Only a two-sided sheet's (a hair
            // card's) can face either way: that one by the skin round it
            if(!cloud.Vertices[index].TwoSided) return 1;
            var count = LandingNeighbours(at, out var around);
            if(count < 4) return Vector3.Dot(normal, at - middle) < 0 ? -1 : 1;
            return Vector3.Dot(normal, at - around / count) < 0 ? -1 : 1;
        }
        part.Dispose();
        part = Time("landing: facings");
        hold.Anchor = anchor;
        hold.AnchorFacing = Vector3.Zero;   // (a new landing: its own facing)
        hold.AnchorSign = Array.ConvertAll(anchor, SignOf);
        hold.Near = near.ToArray();
        hold.NearSign = Array.ConvertAll(hold.Near, SignOf);
        hold.NearPatches = surfaceOn && touch && hold.OwnBody ? SkinPatchesNear(body, pose, cloud, anchorAt, hold.Side, on != null && ArmOrHandSide(on.PartBone) == 1 - hold.Side) : null;
        hold.AnchorCloud = cloud;
        part.Dispose();
        return true;
    }

    /// <summary>The anchored skin as drawn now (target's model space): its spot and facing; and the skin round it
    /// into contactAt / contactNormal (the hand's model space, through <paramref name="toMine"/>).</summary>
    private unsafe bool AnchorNow(HandHold hold, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine,
        out Vector3 spot, out Vector3 facing) {
        using var timing = Time("hands: skin under hand");
        spot = facing = default;
        var cloud = hold.AnchorCloud;
        if(cloud == null || hold.Anchor == null || hold.Near == null) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        var n = 0;
        for(var k = 0; k < hold.Anchor.Length; k++) {
            if(!SkinPointNow(body, pose, cloud, cloud.Vertices[hold.Anchor[k]], out var at, out var normal)) continue;
            spot += at; facing += normal * (hold.AnchorSign?[k] ?? 1); n++;
        }
        if(n == 0) return false;
        spot /= n;
        // (the points' facings cancelling - nearly none left between them: the last clear one kept, not the model's +Z -
        // on a back that's into the body, and the palm turned over for that frame)
        if(facing.Length() / n > 0.35f) hold.AnchorFacing = facing = Vector3.Normalize(facing);
        else facing = hold.AnchorFacing != Vector3.Zero ? hold.AnchorFacing : facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.UnitZ;
        if(hold.NearRow is not { } near || !ReferenceEquals(near.Of, hold.Near)) hold.NearRow = near = new NearPoints(RowOf(cloud), hold.Near);
        foreach(var bone in near.Bones) SkinBoneNow(body, pose, cloud, bone, out _);
        contactOwed = (hold, toMine, turnToMine);
        if(!surfaceOn || hold.NearPatches is not { Patches.Length: > 0 }) ContactsAll();   // (no triangles: the hand goes by these)
        SkinUnder(body, pose, cloud, surfaceOn ? hold.NearPatches : null);
        return true;   // (the spot's found - few points round it for the fingers or not: that sent the hand off the skin)
    }

    // ---------------------------------------------------------------- your palm's skin

    /// <summary>How far your palm's skin sits out from the palm's middle (between the wrist and the middle knuckle),
    /// along the palm's facing - from your hand's mesh (rest pose). 0 if unknown.</summary>
    private float PalmDepth(nint self, int side) {
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return 0;
        if(cloud.PalmDepth[side] >= 0) return cloud.PalmDepth[side];
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_te_{s}", out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{s}", out var middle) ||
            !cloud.Rest.TryGetValue($"j_hito_a_{s}", out var index) || !cloud.Rest.TryGetValue($"j_ko_a_{s}", out var little)) {
            cloud.PalmDepth[side] = 0;
            return 0;
        }
        var centre = Vector3.Lerp(wrist.At, middle.At, 0.6f);
        var normal = SafeNormal(Vector3.Cross(middle.At - wrist.At, index.At - little.At) * (side == 0 ? 1 : -1), Vector3.UnitZ);
        if(config.FlipPalm) normal = -normal;
        var depths = new List<float>();
        foreach(var hp in cloud.Hand[side]) {
            if(hp.Top != $"j_te_{s}") continue;
            var at = hp.Rest;
            var off = at - centre;
            // the palm's own skin: on its side, close to the middle (not the thumb's ball or the wrist)
            if(Vector3.Dot(off, normal) <= 0 || (off - normal * Vector3.Dot(off, normal)).Length() > 0.035f) continue;
            depths.Add(Vector3.Dot(off, normal));
        }
        if(depths.Count < 5) { cloud.PalmDepth[side] = 0; return 0; }
        depths.Sort();
        cloud.PalmDepth[side] = depths[(int)(depths.Count * 0.8f)];
        return cloud.PalmDepth[side];
    }

    // ---------------------------------------------------------------- your torso, for your arm to stay out of

    private readonly List<Vector3> torsoAt = new(), torsoNormal = new();
    // (made once a frame: both hands ask, and the skin's bones are taken once a frame anyway (SkinBoneNow) - the second
    // making came out the same, point for point. What's in the list now: whose torso, made when, and whose were added)
    private int torsoMade = -1, torsoMadeFrame = -1, torsoOwnCount, torsoSerial;
    private nint torsoMadeOf;
    private SkinCloud? torsoMadeFrom;
    private readonly List<nint> torsoAdded = new();
    private int torsoOthersFrame = -1;
    private readonly Dictionary<nint, (SkinCloud Cloud, Vector3 At, Quaternion Turn, Vector3 Scale, Vector3[] Points, Vector3[] Normals)> torsoOthers = new();

    /// <summary>Your torso's skin as drawn now (model space; facings out of the body). False if not known.</summary>
    private unsafe bool BuildTorso(nint self) {
        using var timing = Time("hands: torso");
        torsoAdded.Clear();
        if(torsoMadeOf == self && torsoMadeFrame == renderFrame && skins.TryGetValue(self, out var made) && ReferenceEquals(made, torsoMadeFrom)) {
            torsoAt.RemoveRange(torsoOwnCount, torsoAt.Count - torsoOwnCount);
            torsoNormal.RemoveRange(torsoOwnCount, torsoNormal.Count - torsoOwnCount);
            return true;
        }
        torsoMadeOf = 0;
        torsoMadeFrom = null;
        torsoSerial++;
        torsoAt.Clear();
        torsoNormal.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return false;
        var pose = Pose(self, out _);
        if(pose == null) return false;
        var body = BodyFor(self);
        var middle = Vector3.Zero;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts)) continue;   // (the breasts too: an arm across the chest goes over them)
            if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            torsoAt.Add(at);
            torsoNormal.Add(normal);
            middle += at;
        }
        if(torsoAt.Count < 30) return false;
        middle /= torsoAt.Count;
        var outward = 0;
        for(var i = 0; i < torsoAt.Count; i++) outward += Vector3.Dot(torsoNormal[i], torsoAt[i] - middle) >= 0 ? 1 : -1;
        if(outward < 0) for(var i = 0; i < torsoNormal.Count; i++) torsoNormal[i] = -torsoNormal[i];
        torsoMadeOf = self;
        torsoMadeFrame = renderFrame;
        torsoMadeFrom = cloud;
        torsoOwnCount = torsoAt.Count;
        torsoMade = torsoSerial;
        return true;
    }

    /// <summary>What BuildTorso reads, without making the points (with the elbow's way round the body off nothing reads
    /// them): your torso's skin bones, each taken as it is now. A bone's first read in a frame is what the rest of the
    /// frame sees (the other hand, a pair's, a leash), so they're read here, just as making it did. True where it would
    /// have been made.</summary>
    private unsafe bool ReadTorsoBones(nint self) {
        using var timing = Time("hands: torso");
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return false;
        var pose = Pose(self, out _);
        if(pose == null) return false;
        var body = BodyFor(self);
        // (whether it would have been made: its first 30 points. Then every bone its points hang off, each once - which
        // order they're read in changes nothing, only which are)
        var made = 0;
        var row = RowOf(cloud);
        foreach(var i in row.Torso) if(RowAt(body, pose, cloud, row, i, out _) && RowFacing(cloud, row, i) != Vector3.Zero && ++made >= 30) break;
        foreach(var bone in cloud.TorsoBones ??= TorsoBonesOf(cloud, half: false)) SkinBoneNow(body, pose, cloud, bone, out _);
        return made >= 30;
    }

    /// <summary>As AddTorsoOf, only the skin bones it reads (see ReadTorsoBones).</summary>
    private unsafe void ReadTorsoBonesOf(nint other) {
        using var timing = Time("hands: torso");
        if(!skins.TryGetValue(other, out var cloud) || !cloud.Done || !Root(other, out _, out _, out _)) return;
        var pose = Pose(other, out _);
        if(pose == null) return;
        var body = BodyFor(other);
        foreach(var bone in cloud.TorsoBonesHalf ??= TorsoBonesOf(cloud, half: true)) SkinBoneNow(body, pose, cloud, bone, out _);
    }

    // the bones a torso's points hang off (every point's, or every other one's as AddTorsoOf takes them), each once
    private static int[] TorsoBonesOf(SkinCloud cloud, bool half) {
        var seen = new HashSet<int>();
        var bones = new List<int>();
        var n = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts) || half && (n++ & 1) == 1) continue;
            foreach(var bone in v.Bones) if(seen.Add(bone)) bones.Add(bone);
        }
        return bones.ToArray();
    }

    /// <summary>Someone else's torso (and breasts) added - in your model space - for your arm to go round, not
    /// through (a hug, a hand on their back or their breasts from behind). Every other point: enough to tell skin from
    /// inside, at half the cost.</summary>
    private unsafe void AddTorsoOf(nint other, Vector3 myAt, Quaternion myTurn, Vector3 myScale) {
        using var timing = Time("hands: torso");
        // (added already this frame, from the same spot: the same points again. Only this frame's are kept)
        if(torsoOthersFrame != renderFrame) { torsoOthers.Clear(); torsoOthersFrame = renderFrame; }
        if(torsoOthers.TryGetValue(other, out var kept) && kept.At == myAt && kept.Turn == myTurn && kept.Scale == myScale &&
           skins.TryGetValue(other, out var keptFrom) && ReferenceEquals(keptFrom, kept.Cloud)) {
            if(kept.Points.Length == 0) return;
            torsoAt.AddRange(kept.Points);
            torsoNormal.AddRange(kept.Normals);
            torsoAdded.Add(other);
            return;
        }
        if(!skins.TryGetValue(other, out var cloud) || !cloud.Done || !Root(other, out var theirAt, out var theirTurn, out var theirScale)) return;
        var pose = Pose(other, out _);
        if(pose == null) return;
        var body = BodyFor(other);
        var toMine = Quaternion.Inverse(myTurn);
        var turn = Quaternion.Normalize(toMine * theirTurn);
        var from = torsoAt.Count;
        var middle = Vector3.Zero;
        var n = 0;
        foreach(var v in cloud.Vertices) {
            if(v.Kind is not (ZoneKind.Body or ZoneKind.Breasts) || (n++ & 1) == 1) continue;
            if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            var world = theirAt + Vector3.Transform(at * theirScale, theirTurn);
            var mine = Vector3.Transform(world - myAt, toMine) / myScale;
            torsoAt.Add(mine);
            torsoNormal.Add(SafeNormal(Vector3.Transform(normal, turn), Vector3.UnitZ));
            middle += mine;
        }
        var added = torsoAt.Count - from;
        if(added < 30) {
            torsoAt.RemoveRange(from, added);
            torsoNormal.RemoveRange(from, added);
            torsoOthers[other] = (cloud, myAt, myTurn, myScale, Array.Empty<Vector3>(), Array.Empty<Vector3>());
            return;
        }
        middle /= added;
        var outward = 0;
        for(var i = from; i < torsoAt.Count; i++) outward += Vector3.Dot(torsoNormal[i], torsoAt[i] - middle) >= 0 ? 1 : -1;
        if(outward < 0) for(var i = from; i < torsoNormal.Count; i++) torsoNormal[i] = -torsoNormal[i];
        var keptAt = new Vector3[added];
        var keptNormal = new Vector3[added];
        torsoAt.CopyTo(from, keptAt, 0, added);
        torsoNormal.CopyTo(from, keptNormal, 0, added);
        torsoOthers[other] = (cloud, myAt, myTurn, myScale, keptAt, keptNormal);
        torsoAdded.Add(other);
    }

    /// <summary>How far a point is outside your torso's skin (negative: inside).</summary>
    private float TorsoGap(Vector3 p) {
        if(!TorsoGridFits()) BuildTorsoGrid();
        var best = torsoGridOk && float.IsFinite(p.X + p.Y + p.Z) ? NearestTorso(p) : NearestTorsoEach(p);
        return best < 0 ? float.MaxValue : Vector3.Dot(p - torsoAt[best], torsoNormal[best]);
    }

    // (each point checked: the nearest - the first of them, if some are as near)
    private int NearestTorsoEach(Vector3 p) {
        var best = -1;
        var bestD = float.MaxValue;
        for(var i = 0; i < torsoAt.Count; i++) {
            var d = Vector3.DistanceSquared(p, torsoAt[i]);
            if(d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // ---- the torso's points sorted into cubes: the nearest looked for from the point's own cube outward, ring by ring,
    // till no cube further out can hold a nearer one - the same point as checking them all (ties too: the first), with
    // a few dozen looked at instead of thousands (asked 100+ times a hand a frame: checking them all was most of the
    // hands' time)
    private const float TorsoCube = 0.04f;
    private const int TorsoCubesMost = 1 << 18;
    private bool torsoGridOk;
    private int torsoGridSerial = -1, torsoGridCount = -1;
    private readonly List<nint> torsoGridAdded = new();
    private Vector3 torsoGridMin, torsoGridMax;
    private float torsoGridCube;
    private int torsoNx, torsoNy, torsoNz;
    private int[] torsoCubeStart = Array.Empty<int>(), torsoCubeFill = Array.Empty<int>(), torsoCubePoints = Array.Empty<int>(), torsoPointCube = Array.Empty<int>();

    // (made for what's in the list now: the same torso, the same ones added)
    private bool TorsoGridFits() {
        if(torsoGridSerial != (torsoMadeOf != 0 ? torsoMade : -2) || torsoGridCount != torsoAt.Count || torsoGridAdded.Count != torsoAdded.Count) return false;
        for(var i = 0; i < torsoAdded.Count; i++) if(torsoGridAdded[i] != torsoAdded[i]) return false;
        return true;
    }

    private void BuildTorsoGrid() {
        torsoGridSerial = torsoMadeOf != 0 ? torsoMade : -2;
        torsoGridCount = torsoAt.Count;
        torsoGridAdded.Clear();
        torsoGridAdded.AddRange(torsoAdded);
        torsoGridOk = false;
        // (not one made this frame - the list as it was left: checked the plain way)
        if(torsoMadeOf == 0) return;
        var n = torsoAt.Count;
        if(n == 0) return;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for(var i = 0; i < n; i++) {
            var p = torsoAt[i];
            if(!float.IsFinite(p.X + p.Y + p.Z)) return;   // (one that's not a point: the plain way)
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var spread = max - min;
        if(!float.IsFinite(spread.X + spread.Y + spread.Z)) return;
        var cube = TorsoCube;
        int nx, ny, nz;
        while(true) {
            float fx = spread.X / cube, fy = spread.Y / cube, fz = spread.Z / cube;
            if(fx < TorsoCubesMost && fy < TorsoCubesMost && fz < TorsoCubesMost) {
                nx = (int)fx + 1;
                ny = (int)fy + 1;
                nz = (int)fz + 1;
                if((long)nx * ny * nz <= TorsoCubesMost) break;
            }
            cube *= 2;   // (someone's torso far off: bigger cubes, not millions of them)
        }
        var cubes = nx * ny * nz;
        if(torsoCubeStart.Length < cubes + 1) { torsoCubeStart = new int[cubes + 1]; torsoCubeFill = new int[cubes]; }
        else Array.Clear(torsoCubeStart, 0, cubes + 1);
        if(torsoPointCube.Length < n) { torsoPointCube = new int[n]; torsoCubePoints = new int[n]; }
        for(var i = 0; i < n; i++) {
            var p = torsoAt[i];
            var c = ((int)((p.X - min.X) / cube) * ny + (int)((p.Y - min.Y) / cube)) * nz + (int)((p.Z - min.Z) / cube);
            torsoPointCube[i] = c;
            torsoCubeStart[c + 1]++;
        }
        for(var c = 0; c < cubes; c++) { torsoCubeStart[c + 1] += torsoCubeStart[c]; torsoCubeFill[c] = torsoCubeStart[c]; }
        for(var i = 0; i < n; i++) torsoCubePoints[torsoCubeFill[torsoPointCube[i]]++] = i;   // (in order: a cube's first point first)
        torsoGridMin = min;
        torsoGridMax = max;
        torsoGridCube = cube;
        (torsoNx, torsoNy, torsoNz) = (nx, ny, nz);
        torsoGridOk = true;
    }

    private int NearestTorso(Vector3 p) {
        var cube = torsoGridCube;
        // (off the grid: from the cube nearest it - nothing outside is nearer than its own side's cubes)
        int cx = (int)Math.Clamp(MathF.Floor((p.X - torsoGridMin.X) / cube), 0, torsoNx - 1);
        int cy = (int)Math.Clamp(MathF.Floor((p.Y - torsoGridMin.Y) / cube), 0, torsoNy - 1);
        int cz = (int)Math.Clamp(MathF.Floor((p.Z - torsoGridMin.Z) / cube), 0, torsoNz - 1);
        // (how far it is past the points' outermost on each side, if it is: every point is at least that much further -
        // a hair less, for rounding)
        var past = Vector3.Max(Vector3.Max(torsoGridMin - p, p - torsoGridMax), Vector3.Zero);
        var outside = past.LengthSquared() * 0.9999f;
        var best = -1;
        var bestD = float.MaxValue;
        var rings = Math.Max(torsoNx, Math.Max(torsoNy, torsoNz));
        for(var r = 0; r < rings; r++) {
            // (every cube from this ring out is at least r - 1 cubes away, on top of how far off the grid it is - a
            // quarter cube spare for rounding)
            if(r >= 2) {
                var far = (r - 1.25f) * cube;
                if(bestD < outside + far * far) break;
            }
            int x0 = Math.Max(cx - r, 0), x1 = Math.Min(cx + r, torsoNx - 1);
            int y0 = Math.Max(cy - r, 0), y1 = Math.Min(cy + r, torsoNy - 1);
            int z0 = Math.Max(cz - r, 0), z1 = Math.Min(cz + r, torsoNz - 1);
            for(var x = x0; x <= x1; x++)
            for(var y = y0; y <= y1; y++) {
                var row = (x * torsoNy + y) * torsoNz;
                if(Math.Abs(x - cx) == r || Math.Abs(y - cy) == r)
                    for(var z = z0; z <= z1; z++) NearestIn(row + z, p, ref best, ref bestD);
                else {
                    // (inside the ring's sides: only its two ends)
                    if(cz - r >= 0) NearestIn(row + cz - r, p, ref best, ref bestD);
                    if(r > 0 && cz + r < torsoNz) NearestIn(row + cz + r, p, ref best, ref bestD);
                }
            }
        }
        return best;
    }

    private void NearestIn(int c, Vector3 p, ref int best, ref float bestD) {
        for(var k = torsoCubeStart[c]; k < torsoCubeStart[c + 1]; k++) {
            var i = torsoCubePoints[k];
            var d = Vector3.DistanceSquared(p, torsoAt[i]);
            if(d < bestD || (d == bestD && best >= 0 && i < best)) { bestD = d; best = i; }
        }
    }

    /// <summary>The elbow direction (round the shoulder-to-wrist line) nearest the wanted one whose upper arm and
    /// forearm stay out of your torso.</summary>
    /// <summary><paramref name="wide"/>: any hold but the penis grip - turned up to 90 degrees from the wanted elbow
    /// (round someone you hug), a firmer price on turning, and the forearm's last bit at the wrist not counted (it lies on
    /// what the hand holds).</summary>
    private Vector3 ClearPole(Vector3 shoulder, Vector3 reached, float upperLength, float foreLength, Vector3 dir, float d, Vector3 wanted, Vector3 last, bool wide = false) {
        using var timing = Time("hands: elbow clear");
        if(torsoAt.Count == 0) return wanted;
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * d), -1, 1);
        var sin = MathF.Sqrt(1 - cos * cos);
        float Sunk(Vector3 pole) {
            var elbow = shoulder + dir * upperLength * cos + pole * upperLength * sin;
            var sunk = 0f;
            // (the upper arm's first third is always at the shoulder: not counted)
            float upperR = ArmRadius * config.ArmClearance, foreR = ForearmRadius * config.ArmClearance;
            float Into(Vector3 p, float radius) {
                // the shoulder / armpit: the arm always touches the body there - not counted
                if(Vector3.DistanceSquared(p, shoulder) < ShoulderZone * ShoulderZone) return 0;
                // a light touch is fine; only really sinking in counts
                return MathF.Max(0, radius - TorsoGap(p) - TouchAllowed);
            }
            for(var k = 1; k <= 4; k++) sunk += Into(Vector3.Lerp(shoulder, elbow, 0.25f + k * 0.1875f), upperR);
            for(var k = 0; k <= (wide ? 4 : 5); k++) sunk += Into(Vector3.Lerp(elbow, reached, k / 6f), foreR);
            return sunk;
        }
        var best = wanted;
        var bestCost = float.MaxValue;
        foreach(var degrees in wide ? WidePoleTries : PoleTries) {
            var pole = Vector3.Transform(wanted, Quaternion.CreateFromAxisAngle(dir, degrees * MathF.PI / 180));
            // clear first; then the nearest to the wanted
            // (and sticking with last frame's choice when two are about as good - no hopping between them)
            var stay = last == Vector3.Zero ? 0 : (1 - Vector3.Dot(SafeNormal(last - dir * Vector3.Dot(last, dir), pole), pole)) * 0.02f;
            var cost = Sunk(pole) * 100 + MathF.Abs(degrees) * (wide ? 0.004f : 0.0005f) + stay;
            if(cost < bestCost) { bestCost = cost; best = pole; }
        }
        return best;
    }

    private static readonly float[] PoleTries = { 0, 10, -10, 20, -20, 30, -30, 45, -45, 60, -60, 75, -75 };   // never far from the elbow you set
    private static readonly float[] WidePoleTries = { 0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90 };
    private const float ShoulderZone = 0.12f, TouchAllowed = 0.01f;
    private const float ArmRadius = 0.04f, ForearmRadius = 0.032f;   // model units
}
