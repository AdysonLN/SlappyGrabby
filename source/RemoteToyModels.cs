using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// The toy remote's own models (ToysOnBodies, RemoteToyProps.cs): their numbers, which stand-ins are theirs, how they look, and a stand-in's bones put in place.
// Used by name alone (Globals.cs).
internal static class RemoteToyModels {
    internal const int RemoteVibe = 0, RemotePlug = 1, RemoteRing = 2, RemoteClamps = 3, RemoteToyCount = 4;
    internal static readonly nint[] RemoteToySlots = { 50, 51, 52, 53 };
    internal static bool RemoteToySlot(nint leashed) => leashed >= 50 && leashed <= 53;

    /// <summary>A stand-in's bone put where it goes (world) - <paramref name="scale"/> its real size.</summary>
    internal static unsafe bool PutToyBone(hkaPose* pose, Skeleton* skeleton, int index, Vector3 at, Quaternion turn, Vector3 scale) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        var t = Vector3.Transform(at - rootAt, toModel) / rootScale;
        var q = Quaternion.Normalize(toModel * turn);
        if(!float.IsFinite(t.X + t.Y + t.Z) || !float.IsFinite(q.W + q.X)) return false;
        bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
        bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
        bone->Scale.X = scale.X / rootScale; bone->Scale.Y = scale.Y / rootScale; bone->Scale.Z = scale.Z / rootScale; bone->Scale.W = 1;
        return true;
    }

    /// <summary>The rest of a leash type's bones (its chain, its handle) out of sight where the toy is.</summary>
    internal static unsafe void HideToyBones(hkaPose* pose, Skeleton* skeleton, int from, Vector3 at, Quaternion turn) {
        for(var k = from; k < LeashRopes.LeashBones; k++) PutToyBone(pose, skeleton, LeashBoneN(pose, k), at, turn, new Vector3(0.0001f));
    }

    // ---- the toys' own models (ToyModels/build_toys.py rvibe / rplug / rring / rclamps): their colour, a darker one for
    // their grips and buttons' panels, polished trim, white buttons

    internal static readonly string[] RemoteModelTypes = { "rvibe", "rplug", "rring", "rclamps" };

    internal static string RemoteLook(int kind, Vector3 colour) {
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var second = colour * 0.55f;
        return LookKey(RemoteModelTypes[kind], $"t{R(second.X):x2}{R(second.Y):x2}{R(second.Z):x2}", colour);
    }

    /// <summary>A bone of a toy's model put so that the model's point <paramref name="jointModel"/> is at <paramref name="at"/>
    /// (world), the model turned <paramref name="turn"/>, <paramref name="size"/> its size.</summary>
    internal static unsafe bool PutModelBone(hkaPose* pose, Skeleton* skeleton, int k, Vector3 at, Quaternion turn, Vector3 jointModel, float size) {
        var index = LeashBoneN(pose, k);
        if(index < 0) return false;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        return PutToyBone(pose, skeleton, index, at + Vector3.Transform((boneRest - jointModel) * size, turn), Quaternion.Normalize(turn * boneRestTurn), new Vector3(size));
    }

    /// <summary>A toy's frame (model to world): its Z along <paramref name="along"/>, its Y as near <paramref name="up"/> as
    /// it can be - turned round its Z by <paramref name="spin"/> degrees.</summary>
    internal static Quaternion ToyFrame(Vector3 along, Vector3 up, float spin) {
        along = SafeNormal(along, Vector3.UnitZ);
        var u = up - along * Vector3.Dot(up, along);
        if(u.LengthSquared() < 1e-6f) u = Vector3.Cross(along, MathF.Abs(along.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
        u = Vector3.Normalize(u);
        var turn = Basis(Vector3.Cross(u, along), u, along);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(along, spin * MathF.PI / 180f) * turn);
    }
}
