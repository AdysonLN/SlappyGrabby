using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>Retargets captured tongue bone positions and rotations onto a character's animated jaw and lower lip.</summary>
internal static class TongueRig {
    // The tongue capture came from a female Miqo'te. Reference measurements are
    // local to the facial jaw, in metres. The lower lip and tongue share that frame.
    private static readonly Vector3 CaptureTongueRoot = new(-.00209719f, -.03286743f, -.00029183f);
    private static readonly Quaternion CaptureTongueTurn = new(0, 0, .15643448f, .9876883f);
    private static readonly Quaternion CaptureLipTurn = new(0, 0, -.25881904f, .96592581f);

    internal static unsafe void RetargetTongue(hkaPose* pose, Dictionary<string, int> names,
        (Vector3 At, Quaternion Turn, Vector3 Size)[] local, float reach, float signWeight) {
        var rest = pose->Skeleton->ReferencePose;
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(local.Length, Math.Min(rest.Length, parents.Length));
        bool Joint(string name, out int i) => names.TryGetValue(name, out i) && (uint)i < (uint)count;
        if(reach <= .001f || !Joint("j_f_ago", out var jaw) ||
           !Joint("j_f_bero_01", out var root) || !Joint("j_f_bero_02", out var mid) || !Joint("j_f_bero_03", out var end) ||
           !Joint("j_f_dlip_01_l", out var l1) || !Joint("j_f_dlip_02_l", out var l2) ||
           !Joint("j_f_dlip_01_r", out var r1) || !Joint("j_f_dlip_02_r", out var r2) ||
           parents[root] != jaw || parents[mid] != root || parents[end] != mid ||
           parents[l1] != jaw || parents[r1] != jaw || parents[l2] != l1 || parents[r2] != r1) return;

        var midAt = ToVector(rest[mid].Translation);
        var endAt = ToVector(rest[end].Translation);
        // Stock chains are 13–25 mm per link. Leave unrelated or degenerate rigs alone.
        if(!(midAt.X > .008f && endAt.X > .008f && midAt.Length() < .04f && endAt.Length() < .04f)) return;
        var scale = (midAt.Length() + endAt.Length()) / .030f;
        var fit = Math.Clamp(reach * 2f, 0f, 1f);
        fit *= fit * (3f - 2f * fit);

        // Replay the current lip motion on the capture's rest lip. The difference
        // puts the same tongue pose against the actual, animated lower lip.
        Vector3 LipOffset(int a, int b, float lateral) {
            var actual = local[a].At + Vector3.Transform(local[b].At * local[a].Size, local[a].Turn);
            var baseAt = new Vector3(.04412192f, -.04004943f, lateral) + (local[a].At - ToVector(rest[a].Translation));
            var edge = new Vector3(0, .008f, 0) + (local[b].At - ToVector(rest[b].Translation));
            var turn = CaptureLipTurn * Quaternion.Inverse(TurnOf(rest[a])) * local[a].Turn;
            return actual - scale * (baseAt + Vector3.Transform(edge, turn));
        }
        var offset = (LipOffset(l1, l2, -.0053051f) + LipOffset(r1, r2, .0053051f)) * .5f;
        var move = local[root].At - ToVector(rest[root].Translation);
        var target = offset + scale * (CaptureTongueRoot + move);
        if(!float.IsFinite(target.LengthSquared())) return;
        local[root].At = Vector3.Lerp(local[root].At, target, fit);
        local[mid].At += (local[mid].At - midAt) * ((scale - 1f) * fit);
        local[end].At += (local[end].At - endAt) * ((scale - 1f) * fit);

        // Preserve the animated curl and sway, replacing only the resting joint angles.
        void Align(int i, Quaternion reference) {
            var posed = reference * Quaternion.Inverse(TurnOf(rest[i])) * local[i].Turn;
            local[i].Turn = Quaternion.Normalize(Quaternion.Slerp(local[i].Turn, posed, fit));
        }
        Align(root, CaptureTongueTurn);
        Align(mid, Quaternion.Conjugate(CaptureTongueTurn));
        Align(end, new Quaternion(0, 0, -.08715576f, .99619472f));
        if(signWeight > 0) {
            // The straight interpolation pitches the tip down before it clears
            // the lip. Lift in jaw space and flatten the chain mid-travel,
            // following the same arc in reverse when the tongue retracts.
            var arc = 4f * reach * (1f - reach);
            local[root].At.Y += scale * signWeight * (.0024f * arc + .0024f * reach);
            var pitch = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .14f * arc * signWeight);
            local[root].Turn = Quaternion.Normalize(pitch * local[root].Turn);
        }
    }
}
