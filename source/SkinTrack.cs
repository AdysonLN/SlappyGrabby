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
    // ---------------------------------------------------------------- what Customize+ & co do after us

    internal static Matrix4x4 ToMatrix(Vector3 at, Quaternion turn, Vector3 scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);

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
        body.PreFrame = renderFrame;
        MeasuredRecorded(actor);
    }

    private const float LocalDeltaEase = 0.25f;   // (each frame's measure of Customize+'s turns: this much of the new one)

    private Quaternion[] turnsLeft = [], turnsDrawn = [];   // (UpdateDelta's own: each bone's turn as we left it and as drawn)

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
            for(var i = 0; i < local.Length; i++) local[i] = Matrix4x4.Lerp(oldLocal[i], local[i], LocalDeltaEase);
        body.LocalDelta = local;
        body.Post = posts;
        body.Legs.Drawn(posts);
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

    internal static bool Close(Matrix4x4 a, Matrix4x4 b) {
        const float e = 1e-3f;
        return MathF.Abs(a.M11 - b.M11) < e && MathF.Abs(a.M12 - b.M12) < e && MathF.Abs(a.M13 - b.M13) < e &&
               MathF.Abs(a.M21 - b.M21) < e && MathF.Abs(a.M22 - b.M22) < e && MathF.Abs(a.M23 - b.M23) < e &&
               MathF.Abs(a.M31 - b.M31) < e && MathF.Abs(a.M32 - b.M32) < e && MathF.Abs(a.M33 - b.M33) < e;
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
        var index = BoneIndex(body, pose, cloud.BoneNames[slot]);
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

    /// <summary>The skin point nearest another (at rest) that can be read right now and a hand can rest on - within 15 cm.</summary>
    private unsafe bool NearestReadable(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex of, out Vector3 at, out float restOff) {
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
        bool Ring(float t, out Vector3 middle, List<(Vector3 At, float Weight)>? keep) {
            middle = Vector3.Zero;
            var total = 0f;
            var n = 0;
            foreach(var v in cloud.Vertices) {
                if(v.Chain != chain) continue;
                var near = 1 - MathF.Abs(v.T - t) / band;
                if(near <= 0) continue;
                if(!SkinPointNow(body, pose, cloud, v, out var at, out _)) continue;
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
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> landingInner = new(12);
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
    internal static int LandingBin(float value) => (int)MathF.Floor(value * LandingScale) & (LandingBins - 1);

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

    private int LandingNeighbours(Vector3 at, out Vector3 around) => LandingNeighbours(at, default, out around, out _);

    /// <summary>The landing's skin points within <see cref="LocalReach"/> of a point: how many, and their sum. With the
    /// point's own facing given, also whether skin right by it (2.5 cm) faces the other way - a lining, a hem's inside.</summary>
    private int LandingNeighbours(Vector3 at, Vector3 normal, out Vector3 around, out bool opposed) {
        around = Vector3.Zero;
        opposed = false;
        var count = 0;
        int close = 0, against = 0;
        var facings = normal != Vector3.Zero;
        const float closeBy = 0.025f * 0.025f;
        var words = landingWords;
        if(words < 0 && !facings) {
            around = landingSum;
            return landingPoints.Count;
        }
        if(words <= 0) {
            foreach(var q in landingPoints) {
                var d = Vector3.DistanceSquared(q.At, at);
                if(d > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
                if(facings && d < closeBy) { close++; if(Vector3.Dot(q.Normal, normal) < -0.3f) against++; }
            }
            opposed = against * 5 > close;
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
                var d = Vector3.DistanceSquared(q.At, at);
                if(d > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
                if(facings && d < closeBy) { close++; if(Vector3.Dot(q.Normal, normal) < -0.3f) against++; }
            }
        }
        opposed = against * 5 > close;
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
        // (a rebuilt arm's hand, yours or a pair's, slid onto a breast or the butt: that's skin like the rest)
        var glides = touch && hold.Told != null && hold.ClickedCloud == cloud && SlidOnto(hold) != ZoneKind.Skin && !LalaGuard(hold.Actor);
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
            // (resting anywhere: whole patches of skin too far from the spot aren't worked out - the skin not cut into
            // patches yet: all of it)
            var patches = touch && cloud.Patches != null ? cloud.PatchBoxes.Length : 0;
            if(landingPatches.Length < patches) landingPatches = new byte[patches];
            Array.Clear(landingPatches, 0, patches);
            for(var i = 0; i < cloud.Vertices.Count; i++) {
                var v = cloud.Vertices[i];
                if(touch ? !(ZoneDef.Touchable(v.Kind) || glides && ZoneDef.GlidesOver(v.Kind)) : v.Kind != kind && v.Kind != also) continue;
                // (on your own body: not the touching arm's own skin - it's right by the hand, but not what it rests on)
                if(touch && hold.OwnBody && ArmSide(v.PartBone) == hold.Side) continue;
                if(v.MainBone >= 0 && v.MainBone < patches && PatchTooFar(body, pose, cloud, v.MainBone, spot)) continue;
                if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
                if(touch && Vector3.DistanceSquared(at, spot) > LandingReach * LandingReach) continue;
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
        using(Time("landing: index")) BuildLandingMasks();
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
            var found = landingInner;
            found.Clear();
            foreach(var p in points) {
                if(Edge(p.At, p.Normal)) continue;
                found.Add(p);
                if(found.Count >= 12) break;
            }
            if(found.Count >= 12) inner = found;
        }
        var anchor = new int[12];
        var anchorAt = Vector3.Zero;
        for(var k = 0; k < anchor.Length; k++) { anchor[k] = inner[k].Index; anchorAt += inner[k].At; }
        anchorAt /= anchor.Length;
        // the skin round it, for the fingers to touch
        var near = landingNear;
        near.Clear();
        var reach = 0.16f * 0.16f;
        foreach(var p in points) if(Vector3.DistanceSquared(p.At, anchorAt) < reach) near.Add(p.Index);
        if(near.Count > 450) {
            var step = near.Count / 450f;
            var kept = 0;
            for(var f = 0f; f < near.Count; f += step) near[kept++] = near[(int)f];
            near.RemoveRange(kept, near.Count - kept);
        }
        // each point's outside, from its own neighbourhood: a breast / cheek / shaft bulges, so the outside is away from
        // the middle of the skin round it (one guess for the whole part goes wrong on its far sides)
        // Only indices from this landing's points are queried.
        if(landingByVertex.Length < cloud.Vertices.Count) landingByVertex = new int[cloud.Vertices.Count];
        for(var i = 0; i < points.Count; i++) landingByVertex[points[i].Index] = i;
        // (a breast / cheek: away from its own bone inside it, where that's clear - right to its edges)
        var boneAt = landingBones;
        boneAt.Clear();
        Vector3? BoneOf(int index) {
            var name = cloud.Vertices[index].PartBone;
            if(touch || string.IsNullOrEmpty(name)) return null;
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
            // resting on the skin: the skin's own facing is its outside. Told from the skin round it (below), every hollow
            // came out inside out - the small of the back, an armpit, between the breasts: a fifth of the back's points, half
            // the chest's sides (measured) - and the hand lay palm up, inside the body. So the body's own skin as it faces;
            // something worn too, unless skin right by it faces the other way (a lining, a hem's inside: those from the skin
            // round them, as before - and hair, whose cards face anywhere)
            var vertex = cloud.Vertices[index];
            var faced = touch && vertex.Area != TouchArea.Hair;
            if(faced && vertex.OwnSkin) return 1;
            var count = LandingNeighbours(at, faced ? normal : default, out var around, out var opposed);
            if(faced && !opposed) return 1;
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
        contactAt.Clear();
        contactNormal.Clear();
        for(var k = 0; k < hold.Near.Length; k++) {
            if(!SkinPointNow(body, pose, cloud, cloud.Vertices[hold.Near[k]], out var at, out var normal) || normal == Vector3.Zero) continue;
            contactAt.Add(toMine(at));
            contactNormal.Add(SafeNormal(turnToMine(normal * (hold.NearSign?[k] ?? 1)), Vector3.UnitZ));
        }
        contactVersion++;   // (the grid for finding the nearest of them is made again when next asked)
        return true;   // (the spot's found - few points round it for the fingers or not: that sent the hand off the skin)
    }

    // ---------------------------------------------------------------- your palm's skin

    /// <summary>How far your palm's skin sits out from the palm's middle (between the wrist and the middle knuckle),
    /// along the palm's facing - from your hand's mesh (rest pose). 0 if unknown.</summary>
    private float PalmDepth(nint self, int side) {
        if(Skin(self) is not { } cloud) return 0;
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
}
