using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The game's skeleton asked less often while the hands are posed: the same answers, for a fraction of the time.
public sealed partial class Plugin {
    // The game's own way to a bone (AccessBoneModelSpace, never propagated) goes through every bone after it for its
    // children, each time, to note that they - and it - have been moved in model space. Asked a second time with nobody else
    // at the pose since, it notes the same again. The hands ask ~3000 times a frame for ~200 bones: each once, then straight at it.
    private static unsafe hkaPose* openPose;
    private static int[] openSeen = Array.Empty<int>();
    private static int openRound;

    /// <summary>From here to its end only we touch this pose (the hands, in the bone update).</summary>
    private readonly unsafe ref struct PoseOpen {
        private readonly hkaPose* before;
        public PoseOpen(hkaPose* pose) {
            before = openPose;
            if(openSeen.Length < pose->ModelPose.Length) openSeen = new int[pose->ModelPose.Length];
            openRound++;
            openPose = pose;
        }
        public void Dispose() { openPose = before; openRound++; }
    }

    // a skin's bones by their place in the body's skeleton, looked up by name once (Of the skin, Names the skeleton's)
    private sealed record SkinPlaces(SkinCloud Of, Dictionary<string, int> Names, int[] At);

    /// <summary>BoneIndex of a skin's bone.</summary>
    private static unsafe int SkinBonePlace(Body body, hkaPose* pose, SkinCloud cloud, int slot) {
        if(body.SkinPlaces is { } known && ReferenceEquals(known.Of, cloud) && ReferenceEquals(known.Names, body.Names) && slot < known.At.Length &&
           body.Skeleton == (nint)pose->Skeleton && body.BoneCount == pose->Skeleton->Bones.Length) return known.At[slot];
        var asked = BoneIndex(body, pose, cloud.BoneNames[slot]);
        if(cloud.Done && body.Names is { } names) {
            var at = new int[cloud.BoneNames.Count];
            for(var i = 0; i < at.Length; i++) at[i] = names.TryGetValue(cloud.BoneNames[i], out var index) ? index : -1;
            body.SkinPlaces = new SkinPlaces(cloud, names, at);
        }
        return asked;
    }

    // ---------------------------------------------------------------- points moved with their bones

    // (Vector3.Transform and TransformNormal, sum for sum - without the whole matrix copied for each point and bone)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Moved(Vector3 p, ref Matrix4x4 by) {
        ref var row = ref Unsafe.As<Matrix4x4, Vector4>(ref by);
        return TurnedBy(p, ref by) + Unsafe.Add(ref row, 3);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 TurnedBy(Vector3 way, ref Matrix4x4 by) {
        ref var row = ref Unsafe.As<Matrix4x4, Vector4>(ref by);
        var sum = row * way.X;
        sum = Vector4.MultiplyAddEstimate(Unsafe.Add(ref row, 1), new Vector4(way.Y), sum);
        return Vector4.MultiplyAddEstimate(Unsafe.Add(ref row, 2), new Vector4(way.Z), sum);
    }

    // ---------------------------------------------------------------- the skin points round a hand

    // the points round where a hand landed, theirs only and all in a row (in SkinCloud's Row they're all over it)
    private sealed class NearPoints {
        public readonly int[] Of;            // (HandHold.Near: made for these)
        public readonly BoundPoints Points;
        public readonly Vector3[] Normal;
        public readonly int[] Bones;         // (all they hang on, in the order they're come across)
        public NearPoints(SkinFlat row, int[] of) {
            Of = of;
            var all = row.Points;
            var from = new int[of.Length + 1];
            for(var k = 0; k < of.Length; k++) from[k + 1] = from[k] + all.From[of[k] + 1] - all.From[of[k]];
            var (rest, bones, weights) = (new Vector3[of.Length], new int[from[^1]], new float[from[^1]]);
            Normal = new Vector3[of.Length];
            var met = new List<int>();
            for(var k = 0; k < of.Length; k++) {
                (rest[k], Normal[k]) = (all.Rest[of[k]], row.Normal[of[k]]);
                Array.Copy(all.Bones, all.From[of[k]], bones, from[k], from[k + 1] - from[k]);
                Array.Copy(all.Weights, all.From[of[k]], weights, from[k], from[k + 1] - from[k]);
            }
            foreach(var bone in bones) if(!met.Contains(bone)) met.Add(bone);
            Points = new BoundPoints(rest, from, bones, weights);
            Bones = met.ToArray();
        }
    }

    // your own hand on you goes by the drawn triangles: of the points only those right round the spot are read (which way the
    // skin faces there), so only they're made. Their bones are read when the hand is anchored, as with all of them made at once
    private (HandHold Hold, Func<Vector3, Vector3> ToMine, Func<Vector3, Vector3> TurnToMine)? contactOwed;

    /// <summary>The skin points round this hand, as its bones have just been read: those within <paramref name="within"/> of a spot.</summary>
    private void ContactsMade(HandHold hold, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine, Vector3 spot, float within) {
        contactAt.Clear();
        contactNormal.Clear();
        contactVersion++;   // (the grid for finding the nearest of them is made again when next asked)
        if(hold is not { AnchorCloud: { } cloud, NearRow: { } near }) return;
        var (points, moved, ok) = (near.Points, cloud.FrameMats, cloud.FrameOk);
        for(var k = 0; k < points.Rest.Length; k++) {
            Vector4 sum = default, way = default;
            Vector3 rest = points.Rest[k], normal = near.Normal[k];
            var total = 0f;
            int from = points.From[k], end = points.From[k + 1];
            for(var b = from; b < end; b++) {
                var bone = points.Bones[b];
                if(!ok[bone]) continue;
                sum += Moved(rest, ref moved[bone]) * points.Weights[b];
                total += points.Weights[b];
            }
            if(total < 0.01f) continue;
            var at = toMine((sum / total).AsVector3());
            if(Vector3.Distance(at, spot) > within) continue;
            for(var b = from; b < end; b++) if(ok[points.Bones[b]]) way += TurnedBy(normal, ref moved[points.Bones[b]]) * points.Weights[b];
            var facing = way.AsVector3();
            if(!(facing.LengthSquared() > 1e-10f)) continue;
            facing = Vector3.Normalize(facing);
            if(facing == Vector3.Zero) continue;
            contactAt.Add(at);
            contactNormal.Add(SafeNormal(turnToMine(facing * (hold.NearSign?[k] ?? 1)), Vector3.UnitZ));
        }
    }

    /// <summary>...only those round a spot, all that's asked for.</summary>
    private void ContactsRound(Vector3 spot, float within) {
        if(contactOwed is { } owed) ContactsMade(owed.Hold, owed.ToMine, owed.TurnToMine, spot, within);
    }

    /// <summary>...every one of them.</summary>
    private void ContactsAll() {
        if(contactOwed is not { } owed) return;
        contactOwed = null;
        ContactsMade(owed.Hold, owed.ToMine, owed.TurnToMine, default, float.PositiveInfinity);
    }
}
