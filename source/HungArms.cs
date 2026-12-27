using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>A body's arms as they hang, kept so while the legs tip it under them - else they swing with the hips' lean, and swing back the moment
/// something else has the legs. Noted before, put back after.</summary>
internal sealed unsafe class HungArms {
    private readonly Quaternion[] were = new Quaternion[2];
    private readonly bool[] had = new bool[2];

    internal void Note(Body body, hkaPose* pose, int count) {
        for(var side = 0; side < 2; side++) {
            var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
            had[side] = upper >= 0 && upper < count && Read(pose, upper, out _, out were[side]);
        }
    }

    /// <param name="hang">How much of it: less, folded forward by hand.</param>
    /// <param name="holds">An arm that holds something is left.</param>
    internal void PutBack(Body body, hkaPose* pose, float unit, float hang, Holds.Slots? holds, ref MotionTransform[] model, HashSet<int> touched) {
        Quaternion? Was(int side) => had[side] && !(holds != null && side < holds.Length && holds[side] is { Releasing: false }) ? were[side] : null;
        var now = StanceReach.Read(body, pose, ref model);
        Span<ReachMove> moves = stackalloc ReachMove[2];
        now.Put(moves[..BodyReach.RestoreArms(now.Frame(MotionTransform.Identity, unit), Was(0), Was(1), hang, moves)], touched);
    }
}
