using System.Collections.Generic;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The bones of your own head while it's hidden in first person (PovHead.cs hides it): how each was before, and as it was left.
// Whoever reads or measures a bone asks here, so that the head counts at its own size and place. The two questions are used by name alone.
internal static unsafe class HiddenHead {
    private static readonly Dictionary<(nint Pose, int Bone), (hkQsTransformf Base, hkQsTransformf Result)> povWritten = new();

    /// <summary>(The bone update) this bone's one of your hidden head's: shrunk at the end of the last frame - or of this one, from
    /// PovHead.Apply on. What's been measured on it as drawn has that in it.</summary>
    internal static bool PovHidden(hkaPose* pose, int index) => OnBoneThread && Has(pose, index);

    /// <summary>(The bone update) a bone as read, but still shrunk from the last frame (the face's, not posed again since): as it was before.</summary>
    internal static hkQsTransformf PovUnhidden(hkaPose* pose, int index, in hkQsTransformf now) => OnBoneThread ? Before(pose, index, now) : now;
    // (a copy of a pose, the ghost's: its head's taken as it is there)
    internal static bool PovHidden(PoseView pose, int index) => !pose.Copied && PovHidden(pose.Live, index);
    internal static hkQsTransformf PovUnhidden(PoseView pose, int index, in hkQsTransformf now) => pose.Copied ? now : PovUnhidden(pose.Live, index, now);

    // ---- for PovHead

    internal static bool Any => povWritten.Count > 0;
    internal static bool Has(hkaPose* pose, int index) => povWritten.ContainsKey(((nint)pose, index));
    /// <summary>As it was before it was hidden, if that's how it still is. Else as it is.</summary>
    internal static hkQsTransformf Before(hkaPose* pose, int index, in hkQsTransformf now) =>
        povWritten.TryGetValue(((nint)pose, index), out var last) && Same(now, last.Result) ? last.Base : now;
    internal static void Note(hkaPose* pose, int index, in hkQsTransformf before, in hkQsTransformf left) => povWritten[((nint)pose, index)] = (before, left);

    /// <summary>All but these are forgotten.</summary>
    internal static void Only(HashSet<(nint, int)> bones) {
        if(povWritten.Count > bones.Count) foreach(var gone in new List<(nint, int)>(povWritten.Keys)) if(!bones.Contains(gone)) povWritten.Remove(gone);
    }
    internal static void Forget() => povWritten.Clear();
}
