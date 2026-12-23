using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The head tipped back to drink - a little for a sip, more for the last of a glass - and to blow smoke up and out; down to a
// flame. Before the
// arms: the glass goes to where the lips are then.
public sealed partial class Plugin {
    private const float RpNeckBack = 9, RpHeadBack = 14;   // (degrees, all the way back)
    private readonly Dictionary<nint, float> rpHeads = new();

    private unsafe void RpTiltHead(nint who) {
        var want = RpFaceOf(who) is { } cue && float.IsFinite(cue.Back) ? Math.Clamp(cue.Back, -.8f, 1) : 0;
        // (a kiss, a mouth that's busy, someone being carried: the head's theirs)
        if(faceMoods.TryGetValue(who, out var mood) && (mood.In || mood.KissHide > .01f) || carryPosed.Contains(who)) want = 0;
        var had = rpHeads.TryGetValue(who, out var now);
        if(!had && want == 0) return;
        now += (want - now) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9));
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(who);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao"), chest = BoneIndex(body, pose, "j_sebo_c");
        if(neck < 0 || head < 0 || !Read(pose, chest, out _, out var chestTurn)) return;
        var over = want == 0 && MathF.Abs(now) < .004f;
        var starts = new Dictionary<int, hkQsTransformf>();
        foreach(var index in Subtree(body, pose, neck)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = StartAfterHands(body, who, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(over) {
            rpHeads.Remove(who);
            foreach(var index in starts.Keys) if(!HandsPosed(who, index) && !Lowered(who, index)) body.Last.Remove(index);
            return;
        }
        rpHeads[who] = now;
        var left = Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest))));
        var touched = new HashSet<int>();
        void Back(int index, float degrees) {
            if(Read(pose, index, out var at, out _)) RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(left, -degrees * now * MathF.PI / 180), touched);
        }
        Back(neck, RpNeckBack);
        Back(head, RpHeadBack);
        MoveHungSkeletons(who, pose, starts);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) RememberAfterHands(body, who, index, start, *bone, touched.Contains(index));
        }
    }
}
