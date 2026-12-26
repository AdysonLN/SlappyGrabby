using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Container.Array;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>Somebody taken to stand somewhere they don't: you, in front of what's out of reach.</summary>
internal sealed record Stance(nint Actor, Vector3 At, Quaternion Turn);

/// <summary>A pose to read and to put bones on: one of the game's, or a copy of its bones that nothing else sees. The game's own calls never get a
/// copy: they'd go by the rest of the pose it was copied from, which is the live one's.</summary>
internal readonly unsafe struct PoseView {
    private readonly hkaPose* pose;

    private PoseView(hkaPose* pose, bool copied, Stance? stance) {
        this.pose = pose;
        (Copied, Stance) = (copied, stance);
    }

    /// <summary>One of the game's.</summary>
    public static implicit operator PoseView(hkaPose* live) => new(live, false, null);
    /// <summary>One with bones of its own (ModelPose), all in place, and of <paramref name="stance"/> if that's where its owner is taken to stand.</summary>
    public static PoseView Copy(hkaPose* scratch, Stance? stance = null) => new(scratch, true, stance);

    public readonly bool Copied;
    public readonly Stance? Stance;
    public bool None => pose == null;

    /// <summary>The game's own, for what's only ever done to that.</summary>
    public hkaPose* Live => Copied ? throw new InvalidOperationException("a copy of a pose where only the game's own will do") : pose;

    public hkaSkeleton* Skeleton => pose->Skeleton;
    public byte ModelInSync => pose->ModelInSync;
    public ref hkArray<hkQsTransformf> ModelPose => ref pose->ModelPose;
    public ref hkArray<hkQsTransformf> LocalPose => ref pose->LocalPose;
}
