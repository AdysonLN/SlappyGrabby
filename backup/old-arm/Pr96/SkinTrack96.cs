using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// PR 96's side of SkinTrack.cs (its own version of what's changed there): see Arm96.cs.
public sealed partial class Plugin {
    // (scale x turn x place, put together directly: the same numbers as the three multiplied, without the two products.
    // Anything in it not a number or endless: multiplied, as ever - that spreads it over the matrix the way it always did)
    private static Matrix4x4 ToMatrix96(Vector3 at, Quaternion turn, Vector3 scale) {
        var m = Matrix4x4.CreateFromQuaternion(turn);
        if(!float.IsFinite(at.X + at.Y + at.Z + scale.X + scale.Y + scale.Z + m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33))
            return Matrix4x4.CreateScale(scale) * m * Matrix4x4.CreateTranslation(at);
        m.M11 *= scale.X; m.M12 *= scale.X; m.M13 *= scale.X;
        m.M21 *= scale.Y; m.M22 *= scale.Y; m.M23 *= scale.Y;
        m.M31 *= scale.Z; m.M32 *= scale.Z; m.M33 *= scale.Z;
        m.M41 = at.X; m.M42 = at.Y; m.M43 = at.Z;
        return m;
    }
    // (UpdateDelta96's own, UI thread only: each bone's turn and place before / after, and their undoing)
    private Matrix4x4[] rigidPre = Array.Empty<Matrix4x4>(), rigidPost = Array.Empty<Matrix4x4>(),
        rigidPreUndo = Array.Empty<Matrix4x4>(), rigidPostUndo = Array.Empty<Matrix4x4>();
    private bool[] rigidOk = Array.Empty<bool>();

    /// <summary>UI thread: each bone's change from how we left it to how it's drawn (Customize+ scaling and the like).</summary>
    private unsafe void UpdateDelta96(nint actor) {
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
            var post = ToMatrix96(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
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
    private unsafe bool CancelAfterUs96(Body record, Body body, hkaPose* pose, int root, int handRoot, out Matrix4x4 wantedHand, bool fingers = true, float share = 1) {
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
            cancelWanted[index] = ToMatrix96(ToVector(bone->Translation), new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W), ToVector(bone->Scale));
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
                parentSet = ToMatrix96(ToVector(p->Translation), Quaternion.Normalize(new Quaternion(p->Rotation.X, p->Rotation.Y, p->Rotation.Z, p->Rotation.W)), Vector3.One);
                undoOk = Matrix4x4.Invert(parentSet, out parentUndo);
            }
            var own = fingerBones != null && fingerBones.Contains(index) ? Matrix4x4.Identity : local[index];
            if(share < .999f) own = ToMatrix96(own.Translation * share, Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, RigidTurn(own), share)), Vector3.One);
            if(!Matrix4x4.Invert(own, out var undo) || !undoOk) return false;
            var set = undo * cancelRigid[index] * parentUndo * parentSet;
            var turn = RigidTurn(set);
            var at = set.Translation;
            if(!float.IsFinite(at.X) || !float.IsFinite(turn.W)) return false;
            cancelWritten[index] = ToMatrix96(at, turn, Vector3.One);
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

    // (CancelAfterUs96' own, bone update only)
    private int cancelRounds;
    private int[] cancelRound = Array.Empty<int>();
    private Matrix4x4[] cancelWanted = Array.Empty<Matrix4x4>(), cancelWritten = Array.Empty<Matrix4x4>(), cancelRigid = Array.Empty<Matrix4x4>(), cancelUndo = Array.Empty<Matrix4x4>();
    private bool[] cancelUndoOk = Array.Empty<bool>();
    private readonly List<(int Index, Vector3 At, Quaternion Turn, Vector3 Scale)> cancelSets = new();

    /// <summary>A skin bone's rest-to-drawn-now transform (cached per frame).</summary>
    private unsafe bool SkinBoneNow96(Body body, hkaPose* pose, SkinCloud cloud, int slot, out Matrix4x4 m) {
        m = Matrix4x4.Identity;
        if(cloud.FrameStamp.Length != cloud.BoneNames.Count) {
            cloud.FrameStamp = new int[cloud.BoneNames.Count];
            cloud.FrameMats = new Matrix4x4[cloud.BoneNames.Count];
            cloud.FrameOk = new bool[cloud.BoneNames.Count];
            cloud.RestUndo = new Matrix4x4[cloud.BoneNames.Count];
            for(var b = 0; b < cloud.BoneNames.Count; b++) {
                cloud.FrameStamp[b] = -1;
                cloud.RestUndo[b] = cloud.Rest.TryGetValue(cloud.BoneNames[b], out var rest) &&
                    Matrix4x4.Invert(ToMatrix96(rest.At, rest.Turn, rest.Scale), out var undo) ? undo : Matrix4x4.Identity;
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
            var was = ToMatrix96(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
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
        var now = ToMatrix96(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
        m = cloud.RestUndo[slot] * now * (inBody ? DeltaOf(body, index) : Matrix4x4.Identity);
        cloud.FrameMats[slot] = m;
        if(!inBody) m = cloud.FrameMats[slot] = m * PhoneHungShift(body.Actor, bonePose);
        cloud.FrameOk[slot] = true;
        m = CrouchShownBone(body, pose, cloud, slot, m);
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
        public readonly int[] Torso;                                           // (...and your torso, the breasts with it: ReadTorsoBones96)
        public readonly (int Point, sbyte Leg)[] Round;                        // (...and BodyRoundNow's, ReachRound.cs: which leg bar's - a foot's -1, none OffLeg)
        public readonly (int Point, float T)[][] Shaft;                        // (...by penis chain: its own, and how far along it each is - PenisRing96)
        public readonly Dictionary<(int Approach, bool Other, int Side), (TouchPreset? Shape, sbyte Side, bool Known)[]> Shapes = new();   // (each one's hand shape, as asked for: PresetWayAround96)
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
            if((uint)bone >= (uint)cloud.FrameStamp.Length || cloud.FrameStamp[bone] != renderFrame) SkinBoneNow96(body, pose, cloud, bone, out _);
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
    private unsafe bool NearestReadable96(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex of, out Vector3 at, out float restOff) {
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

    /// <summary>The shaft where the hand is, from the skin points that far along it (as drawn now, its character's
    /// model space): the middle, which way it runs, and how thick it is there.</summary>
    private unsafe bool PenisRing96(HandHold hold, SkinCloud cloud, out Vector3 centre, out Vector3 axis, out float radius) {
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
    private float[] sortBy = Array.Empty<float>();   // (SortBy's)
    private int[] sortAt = Array.Empty<int>();

    /// <summary>The places 0 to <paramref name="count"/>, sorted by what's been put in sortBy for each.</summary>
    private ReadOnlySpan<int> SortBy(int count) {
        for(var k = 0; k < count; k++) sortAt[k] = k;
        Array.Sort(sortBy, sortAt, 0, count);
        return sortAt.AsSpan(0, count);
    }
    private void SortRoom(int count) { if(sortBy.Length < count) (sortBy, sortAt) = (new float[count * 2], new int[count * 2]); }

    /// <summary>Picks the skin points the hand lands on (the dozen nearest the grip's spot) and the skin around them
    /// (for the fingers). Spots in the target's model space.</summary>
    private unsafe bool AnchorHand96(HandHold hold, SkinCloud cloud, ZoneKind kind, Vector3 spot) {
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
    private unsafe bool AnchorNow96(HandHold hold, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine,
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
        foreach(var bone in near.Bones) SkinBoneNow96(body, pose, cloud, bone, out _);
        contactOwed = (hold, toMine, turnToMine);
        if(!surfaceOn || hold.NearPatches is not { Patches.Length: > 0 }) ContactsAll();   // (no triangles: the hand goes by these)
        SkinUnder(body, pose, cloud, surfaceOn ? hold.NearPatches : null);
        return true;   // (the spot's found - few points round it for the fingers or not: that sent the hand off the skin)
    }

    /// <summary>What BuildTorso reads, without making the points (with the elbow's way round the body off nothing reads
    /// them): your torso's skin bones, each taken as it is now. A bone's first read in a frame is what the rest of the
    /// frame sees (the other hand, a pair's, a leash), so they're read here, just as making it did. True where it would
    /// have been made.</summary>
    private unsafe bool ReadTorsoBones96(nint self) {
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
        foreach(var bone in cloud.TorsoBones ??= TorsoBonesOf(cloud, half: false)) SkinBoneNow96(body, pose, cloud, bone, out _);
        return made >= 30;
    }
}
