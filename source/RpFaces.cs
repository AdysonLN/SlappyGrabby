using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// The face with a prop: lips to a glass's rim and round a cigarette, cheeks drawn in on a drag, blown out after, the mouth
// stretched for lipstick and pressed together when it's on, a smile over flowers. What the scene says each moment; worn as a
// sign's face is, over the idle one - and over a DPS's own: the mouth and the cheeks, the brows and the eyes stay that one's.
/// <param name="scene">Null: there never was a prop.</param>
/// <param name="any">Whether anyone has one now.</param>
/// <param name="elsewhere">Whether somebody's face is somebody else's to say, a prop or not.</param>
internal sealed class PropFaces(Func<PropScene?> scene, Func<bool> any, Func<nint, bool> elsewhere, PropHeads.Others head, PropThroats.Others throat) {
    internal readonly PropMouths Mouths = new();
    internal readonly PropHeads Heads = new(head);
    private readonly PropThroats throats = new(throat);

    internal static class RpFaceLayers {
        public static readonly FaceDelta[] LidLeft = Array.FindAll(FaceBlink, d => d.Bone.EndsWith("_l", StringComparison.Ordinal)), LidRight = Array.FindAll(FaceBlink, d => d.Bone.EndsWith("_r", StringComparison.Ordinal));
        public static readonly FaceDelta[] Pucker = Array.FindAll(IdlePose.PuckerUp(), d => PreviewRegion(d.Bone) == FaceRegion.Mouth);
        public static readonly FaceDelta[] Smile = Array.FindAll(FaceSmile, d => PreviewRegion(d.Bone) is FaceRegion.Cheeks or FaceRegion.Brows);
        public static readonly FaceDelta[] SmileLips = IdleLips(.85f, .95f);
        /// <summary>Lips parted round something and closed on it: how far each part goes, by how thick that is - ahead, up or down
        /// out of its way, in from the corners.</summary>
        public static readonly (string Bone, float Ahead, float Off, float In)[] Round = {
            ("ulip_01", .16f, .20f, .14f), ("ulip_02", .16f, .36f, .14f), ("umlip_01", .16f, -.02f, .42f), ("umlip_02", .16f, -.16f, .42f), ("uslip", .06f, 0, .34f),
            ("dlip_01", .16f, -.32f, .14f), ("dlip_02", .16f, -.46f, .14f), ("dmlip_01", .16f, 0, .42f), ("dmlip_02", .16f, .14f, .42f), ("dslip", .06f, 0, .34f),
        };
    }

    /// <summary>One of them isn't there any more, or is somebody else: nothing kept of their face.</summary>
    internal void Forget(nint who) {
        Mouths.Forget(who);
        Heads.Forget(who);
    }

    internal void Clear() {
        Mouths.Clear();
        Heads.Clear();
    }

    /// <summary>(Each frame, once the faces are posed) whoever swallows.</summary>
    internal void Throats() { if(scene() is { } its) throats.RpThroats(its); }

    /// <summary>What a prop has someone's face do now. Null: nothing.</summary>
    internal FaceCue? RpFaceOf(nint actor) {
        if(scene() is not { } its || !any()) return null;
        FaceCue? most = null;
        foreach(var cue in its.Faces) if(cue.Actor == actor && cue.Show > .001f && (most is not { } had || cue.Show > had.Show)) most = cue;
        return most;
    }

    internal const float RpFaceTakes = .4f;                 // (shown so much, the mouth's all its own: one that only hangs there, too, has to be held)

    /// <summary>...over a DPS's face: none with something else in the mouth, nor where a face is somebody else's to say.</summary>
    internal SignExpression RpFaceOver(nint actor, FaceMood m) => m.Mouth || elsewhere(actor) ? default : RpFaceFor(actor) ?? default;

    private const float RpHollowMost = .3f;                // (a drag: the cheeks only a little in)

    /// <summary>A face for this moment, as a sign's: null - none.</summary>
    internal SignExpression? RpFaceFor(nint actor) {
        if(RpFaceOf(actor) is not { } cue || !float.IsFinite(cue.Mouth + cue.Pucker + cue.Inhale + cue.Lids + cue.Smile + cue.Show)) return null;
        return new SignExpression(Gesture.None, Math.Clamp(cue.Show, 0, 1), 0, 0, Math.Clamp(cue.Lids, 0, 1), Math.Clamp(cue.Smile, 0, 1), Math.Clamp(cue.Mouth, 0, 1), 0, 0, 0, 0) {
            Prop = true, Pucker = Math.Clamp(cue.Pucker, 0, 1), Hollow = Math.Clamp(cue.Inhale, 0, 1) * RpHollowMost, Swallow = Math.Clamp(cue.Swallow, 0, 1),
            // (as much as it is, however little of the face is shown; the body's own metres)
            Round = float.IsFinite(cue.Round) ? Math.Clamp(cue.Round / MathF.Max(Mouths.LipsOf(actor)?.Scale ?? 1, .05f) / MathF.Max(cue.Show, .2f), 0, .012f) : 0,
        };
    }
}
