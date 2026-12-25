using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The ghost's hand pass runs in the frame the real hands are posed in, just before them. What a pass keeps for the rest of the
// frame is put back after it, so the real hands find the frame as the ghost found it: each skin bone read once a frame
// (SkinBoneNow96, its matrices with it: a bone read again by the ghost keeps what it was read as), your torso, someone else's
// torso, an arm come forward to a hand on it (ArmMeet), how wide each hand's grip is eased to (GripTables), and what's set for
// the hand being posed (the tube it wraps, the skin under it, the points round it still to be made).
public sealed partial class Plugin {
    private (HandHold? Wrap, bool Tube, Vector3 TubeAt, Vector3 TubeDir, float TubeRadius, float TubeSlope, float Thickness, float Close, Matrix4x4 Delta, bool Contact,
        (HandHold Hold, Func<Vector3, Vector3> ToMine, Func<Vector3, Vector3> TurnToMine)? Owed, SkinMesh? UnderMesh, SkinNear UnderNear) ghostHand;
    private readonly List<Vector3> ghostContactAt = new(), ghostContactNormal = new();
    private readonly Dictionary<SkinCloud, (int[] Stamps, int[] Kept, Matrix4x4[]? Mats, bool[]? Ok)> ghostStamps = new();
    private readonly List<((nint Actor, int Side) Key, GripState State, float LogWidth, bool Far, float FarMix)> ghostGrips = new();
    private readonly List<KeyValuePair<(nint Actor, int Side), MetTurn96>> ghostMet = new();
    private readonly List<KeyValuePair<nint, (SkinCloud Cloud, Vector3 At, Quaternion Turn, Vector3 Scale, Vector3[] Points, Vector3[] Normals)>> ghostOthers = new();
    private int ghostTorsoFrame, ghostOthersFrame;
    private nint ghostTorsoOf;

    private void KeepFrameForGhost() {
        ghostStamps.Clear();
        foreach(var cloud in skins.Values) {
            // (nothing read yet this frame - the usual case: the stamps alone, every bone the ghost reads is read again)
            var any = Array.IndexOf(cloud.FrameStamp, renderFrame) >= 0;
            ghostStamps[cloud] = (cloud.FrameStamp, (int[])cloud.FrameStamp.Clone(), any ? (Matrix4x4[])cloud.FrameMats.Clone() : null, any ? (bool[])cloud.FrameOk.Clone() : null);
        }
        ghostGrips.Clear();
        foreach(var (key, st) in gripStates) ghostGrips.Add((key, st, st.LogWidth, st.Far, st.FarMix));
        ghostMet.Clear();
        ghostMet.AddRange(metArms96);
        (ghostTorsoFrame, ghostTorsoOf, ghostOthersFrame) = (torsoMadeFrame, torsoMadeOf, torsoOthersFrame);
        ghostOthers.Clear();
        ghostOthers.AddRange(torsoOthers);
        ghostHand = (wrapHold, tubeOn, tubeAt, tubeDir, tubeRadius, tubeSlope, fingerThickness, closeThickness, fingerDelta, contactOn, contactOwed, underMesh, underNear);
        ghostContactAt.Clear();
        ghostContactAt.AddRange(contactAt);
        ghostContactNormal.Clear();
        ghostContactNormal.AddRange(contactNormal);
    }

    private void PutFrameBackAfterGhost() {
        // (a cloud read for the first time by the ghost, or loaded meanwhile: nothing of this frame on it)
        foreach(var cloud in skins.Values)
            if(ghostStamps.TryGetValue(cloud, out var kept) && ReferenceEquals(cloud.FrameStamp, kept.Stamps)) {
                Array.Copy(kept.Kept, kept.Stamps, kept.Kept.Length);
                if(kept.Mats != null && kept.Ok != null) { Array.Copy(kept.Mats, cloud.FrameMats, kept.Mats.Length); Array.Copy(kept.Ok, cloud.FrameOk, kept.Ok.Length); }
            } else Array.Fill(cloud.FrameStamp, -1);
        ghostStamps.Clear();
        // (a hand's grip the ghost started: gone again; one it eased: as it was)
        gripStates.Clear();
        foreach(var (key, st, logWidth, far, farMix) in ghostGrips) { (st.LogWidth, st.Far, st.FarMix) = (logWidth, far, farMix); gripStates[key] = st; }
        ghostGrips.Clear();
        metArms96.Clear();
        foreach(var (key, met) in ghostMet) metArms96[key] = met;
        // (your torso made by the ghost: made again)
        if(torsoMadeFrame != ghostTorsoFrame || torsoMadeOf != ghostTorsoOf) torsoMadeOf = 0;
        torsoOthersFrame = ghostOthersFrame;
        torsoOthers.Clear();
        foreach(var (key, kept) in ghostOthers) torsoOthers[key] = kept;
        (wrapHold, tubeOn, tubeAt, tubeDir, tubeRadius, tubeSlope, fingerThickness, closeThickness, fingerDelta, contactOn, contactOwed, underMesh, underNear) = ghostHand;
        ghostHand = default;
        contactAt.Clear();
        contactAt.AddRange(ghostContactAt);
        contactNormal.Clear();
        contactNormal.AddRange(ghostContactNormal);
        contactVersion++;   // (the grids made from them made again)
    }
}
