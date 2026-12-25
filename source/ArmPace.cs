using System;
using System.Numerics;
using ArmPath = Ape.ArmWay;
using SolvedArm = Ape.ArmPose;

namespace GrabbySlappy;

// APE's way of a hand round the body has most of it in a small part of its share where the arm has to cross over: gone along evenly, the hand
// whipped through there - 28 cm in a frame to the far breast, 21 to a cheek. So: no further along in a frame than a quick hand gets.
public sealed partial class Plugin {
    private const float ArmQuickest = 4f;                    // (m/s, the wrist's)

    /// <summary>How far along that way the arm may be by now: as far as asked, or as the wrist gets in that time from where it was.</summary>
    private static float ArmPaced(ArmPath way, in Ape.ArmFrame frame, in SolvedArm to, ArmBody made, in Matrix4x4 metres, int wrist, float was, float asked, float dt) {
        if(!way.Found || !frame.IsValid || wrist < 0 || wrist >= made.Model.Length || MathF.Abs(asked - was) < 1e-4f) return asked;
        var most = ArmQuickest * Math.Clamp(dt, .001f, .05f);
        var kept = made.Paced ??= new Matrix4x4[made.Model.Length];
        made.Model.CopyTo(kept, 0);
        var from = At(way, frame, to, made, metres, wrist, was);
        var got = 1f;
        if(Vector3.Distance(At(way, frame, to, made, metres, wrist, asked), from) > most) {
            float low = 0, high = 1;
            for(var round = 0; round < 6; round++) {
                var middle = (low + high) / 2;
                if(Vector3.Distance(At(way, frame, to, made, metres, wrist, was + (asked - was) * middle), from) > most) high = middle; else low = middle;
            }
            got = MathF.Max(low, 1 / 64f);                   // (always on, however little)
        }
        kept.CopyTo(made.Model, 0);
        return was + (asked - was) * got;

        static Vector3 At(ArmPath way, in Ape.ArmFrame frame, in SolvedArm to, ArmBody made, in Matrix4x4 metres, int wrist, float share) {
            made.Paced!.CopyTo(made.Model, 0);
            if(share > 0) way.Write(SmoothStep(MathF.Min(share, 1)), frame, to, made.Model, metres);
            return Vector3.Transform(made.Model[wrist].Translation, metres);
        }
    }
}
