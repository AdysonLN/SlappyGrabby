using System;
using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal static readonly WrittenOn<(hkQsTransformf Base, hkQsTransformf Result)> mouthWritten = new();
    // (each written this frame, and as it was drawn after - Customize+ & co on top: taken once the frame's rendered)
    private readonly HashSet<(nint Pose, int Bone)> mouthWrittenNow = new();
    internal static readonly WrittenOn<hkQsTransformf> mouthDrawn = new();

    /// <summary>The face's bone as the game has it now - our last write undone first if nothing's posed it since.</summary>
    private unsafe bool MouthStart(hkaPose* pose, int index, out hkQsTransformf start) {
        start = default;
        if(index < 0 || index >= pose->ModelPose.Length) return false;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        // (...or still as drawn: not posed again, but changed after us - Customize+: taken as new, its change went on twice)
        var drawnStill = mouthDrawn.Remove(pose, index, out var drawn) && Near(*bone, drawn);
        if(mouthWritten.TryGetValue(pose, index, out var was) && (SameBone(*bone, was.Result) || drawnStill)) *bone = was.Base;
        start = *bone;
        return true;
    }

    private unsafe void MouthWrite(hkaPose* pose, int index, hkQsTransformf start, hkQsTransformf result) {
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null || !float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) return;
        *bone = result;
        mouthWritten[pose, index] = (start, result);
        mouthWrittenNow.Add(((nint)pose, index));
    }
}
