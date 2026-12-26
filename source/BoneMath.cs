using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The maths of one bone's place, turn and size, as the game keeps them. It reads and poses nothing: that's Skeletons'. Used by name alone (Globals.cs).
internal static class BoneMath {
    internal static Vector3 V(FFXIVClientStructs.Havok.Common.Base.Math.Vector.hkVector4f v) => new(v.X, v.Y, v.Z);
    internal static Quaternion Q(FFXIVClientStructs.Havok.Common.Base.Math.Quaternion.hkQuaternionf q) => new(q.X, q.Y, q.Z, q.W);
    internal static Quaternion DpsQ(hkQsTransformf t) => new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);

    internal static (Vector3 At, Quaternion Turn, Vector3 Size) Relative(hkQsTransformf parent, hkQsTransformf child) {
        var pTurn = Quaternion.Conjugate(Q(parent.Rotation));
        var pSize = V(parent.Scale);
        var at = Vector3.Transform(V(child.Translation) - V(parent.Translation), pTurn);
        var size = V(child.Scale);
        if(MathF.Abs(pSize.X) > 1e-5f && MathF.Abs(pSize.Y) > 1e-5f && MathF.Abs(pSize.Z) > 1e-5f) { at /= pSize; size /= pSize; }
        return (at, Quaternion.Normalize(pTurn * Q(child.Rotation)), size);
    }

    internal static hkQsTransformf Compose(hkQsTransformf parent, (Vector3 At, Quaternion Turn, Vector3 Size) local) {
        var pTurn = Q(parent.Rotation);
        var pSize = V(parent.Scale);
        var at = V(parent.Translation) + Vector3.Transform(local.At * pSize, pTurn);
        var turn = Quaternion.Normalize(pTurn * local.Turn);
        var size = pSize * local.Size;
        var r = parent;
        r.Translation.X = at.X; r.Translation.Y = at.Y; r.Translation.Z = at.Z;
        r.Rotation.X = turn.X; r.Rotation.Y = turn.Y; r.Rotation.Z = turn.Z; r.Rotation.W = turn.W;
        r.Scale.X = size.X; r.Scale.Y = size.Y; r.Scale.Z = size.Z;
        return r;
    }

    internal static hkQsTransformf Blend(hkQsTransformf a, hkQsTransformf b, float t) {
        var result = b;
        var at = Vector3.Lerp(ToVector(a.Translation), ToVector(b.Translation), t);
        var turn = Quaternion.Slerp(new Quaternion(a.Rotation.X, a.Rotation.Y, a.Rotation.Z, a.Rotation.W),
            new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W), t);
        var scale = Vector3.Lerp(ToVector(a.Scale), ToVector(b.Scale), t);
        result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
        result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
        result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
        return result;
    }

    internal static Matrix4x4 ToMatrix(Vector3 at, Quaternion turn, Vector3 scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
}
