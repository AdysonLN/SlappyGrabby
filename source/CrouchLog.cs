using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>What's written down about your crouch while the debug logging's on.</summary>
internal sealed unsafe class CrouchLog {
    private double at;
    /// <summary>A second since the last line.</summary>
    internal bool Due => clock.Elapsed.TotalSeconds - at > 1.0;

    /// <summary>(Debug logging on) your left leg crouched: where the game had the ankle and the toes, where the legs wanted
    /// the knee and the ankle, where they ended up - and, last frame, where they were left against where they were drawn
    /// (Customize+ & co after us). Model space, mm.</summary>
    internal void Say(nint who, Body body, hkaPose* pose, float level, Vector3 ankleGame, Vector3 toeGame, (Vector3 Knee, Vector3 Ankle) wanted, float lift, KissStance? stance, float standDrop) {
        at = clock.Elapsed.TotalSeconds;
        int hip = BoneIndex(body, pose, "j_asi_a_l"), knee = BoneIndex(body, pose, "j_asi_b_l"), ankle = BoneIndex(body, pose, "j_asi_d_l"), toe = BoneIndex(body, pose, "j_asi_e_l");
        if(!Read(pose, hip, out var hipAt, out _) || !Read(pose, knee, out var kneeAt, out _) || !Read(pose, ankle, out var ankleAt, out _) || !Read(pose, toe, out var toeAt, out _)) return;
        var legs = Crouching.Legs(level);
        var line = new System.Text.StringBuilder(FormattableString.Invariant($"level {level:0.00} {(legs.Kneel ? "on the knees" : "squatting")} (drop {legs.Drop:0.000}), heels lift {lift * 1000f:0} mm"));
        if(stance is { } st)
            line.Append(FormattableString.Invariant($", put right for how it's drawn: down {st.CompShown * 1000f:0.0} mm (the knees {st.Drawn.KneesBelow * 1000f:0.0} below a squat's feet; standing the feet are drawn {standDrop * 1000f:0.0})"));
        line.Append(" | left leg: hip ").Append(Mm(hipAt)).Append(" knee ").Append(Mm(kneeAt)).Append(" (wanted ").Append(Mm(wanted.Knee)).Append(')')
            .Append(" ankle ").Append(Mm(ankleAt)).Append(" (wanted ").Append(Mm(wanted.Ankle)).Append(", the game's ").Append(Mm(ankleGame)).Append(')')
            .Append(" toes ").Append(Mm(toeAt)).Append(" (the game's ").Append(Mm(toeGame)).Append(')');
        var measured = BodyFor(who).Legs;
        if(measured.Has(ankle) && measured.Has(toe) && measured.Has(knee)) {
            line.Append(" | last frame, left by us -> drawn: ankle ").Append(Mm(measured.LeftAt(ankle))).Append(" -> ").Append(Mm(measured.DrawnAt(ankle)))
                .Append(", toes ").Append(Mm(measured.LeftAt(toe))).Append(" -> ").Append(Mm(measured.DrawnAt(toe)))
                .Append(", knee ").Append(Mm(measured.LeftAt(knee))).Append(" -> ").Append(Mm(measured.DrawnAt(knee)));
        }
        else line.Append(" | as drawn: not measured yet");
        Log.Trace("crouch", line.ToString());
    }
}
