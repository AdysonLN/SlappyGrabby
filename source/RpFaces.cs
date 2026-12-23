using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// The face with a prop: lips to a glass's rim and round a cigarette, cheeks drawn in on a drag, blown out after, the mouth
// stretched for lipstick and pressed together when it's on, a smile over flowers. What the scene says each moment; worn as a
// sign's face is, over the idle one (a DPS's own goes first).
public sealed partial class Plugin {
    private static class RpFaceLayers {
        public static readonly FaceDelta[] Pucker = Array.FindAll(IdlePose.PuckerUp(), d => PreviewRegion(d.Bone) == FaceRegion.Mouth);
        public static readonly FaceDelta[] Smile = Array.FindAll(FaceSmile, d => PreviewRegion(d.Bone) is FaceRegion.Cheeks or FaceRegion.Brows);
        public static readonly FaceDelta[] SmileLips = IdleLips(.85f, .95f);
    }

    private FaceCue? RpFaceOf(nint actor) {
        if(rpScene is not { } scene || rpItems.Count == 0) return null;
        FaceCue? most = null;
        foreach(var cue in scene.Faces) if(cue.Actor == actor && cue.Show > .001f && (most is not { } had || cue.Show > had.Show)) most = cue;
        return most;
    }

    /// <summary>A face for this moment, as a sign's: null - none.</summary>
    private SignExpression? RpFaceFor(nint actor) {
        if(RpFaceOf(actor) is not { } cue || !float.IsFinite(cue.Mouth + cue.Pucker + cue.Inhale + cue.Lids + cue.Smile + cue.Show)) return null;
        return new SignExpression(Gesture.None, Math.Clamp(cue.Show, 0, 1), 0, 0, Math.Clamp(cue.Lids, 0, 1), Math.Clamp(cue.Smile, 0, 1), Math.Clamp(cue.Mouth, 0, 1), 0, 0, 0, 0) {
            Prop = true, Pucker = Math.Clamp(cue.Pucker, 0, 1), Hollow = Math.Clamp(cue.Inhale, 0, 1), Swallow = Math.Clamp(cue.Swallow, 0, 1),
        };
    }
}
