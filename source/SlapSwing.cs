using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A slap as an arm does it. The arm's posed on the spot - the hit - and each joint swung back from there: let go in turn, the
// upper arm first, the elbow late, the wrist last. Blended in from the animation while that runs, which is what makes the loop at the
// back. On it a moment, the wrist kicked back, the hand off it, and home. (Worked out with an arm that has weight and strength: Slap logic.)
/// <summary>Speed at the hit (m/s); from the click to it, the strike itself (s); the body turned away before (degrees); on the skin
/// (s); the wrist kicked back (degrees); home (s); how far round from its own side it comes (degrees).</summary>
internal readonly record struct SlapKind(float Speed, float Takes, float Strike, float Turn, float Stays, float Kick, float Back, float Round);

/// <summary>One slap: its times and how much of it is on. What the joints do for that is APE's (ArmPlacer.Strike).</summary>
internal sealed class SlapSwing {
    private static readonly SlapKind SlapLight = new(3, .30f, .10f, 4, .025f, 22, .45f, 7), SlapNormal = new(6, .36f, .11f, 8, .035f, 34, .55f, 11);
    private const float SlapAgainNormal = .24f, SlapAgainLight = .22f;   // (clicked again before the arm's home: from where it is)
    private const float SlapElbow = .42f, SlapWrist = .13f;   // (who does how much of the speed: the upper arm the rest)
    internal static float NormalTakes => SlapNormal.Takes;

    /// <summary>Which one it is: by where it lands - so pairs have the same without being told.</summary>
    private static SlapKind SlapKindFor(ZoneKind zone) => zone is ZoneKind.Penis or ZoneKind.Balls ? SlapLight : SlapNormal;

    private const float D = MathF.PI / 180;
    private readonly SlapKind kind;
    private float elapsed, after;   // (from the click to the hit, then since the hit)
    private ArmStrike strike;       // (how fast each joint goes at the hit, and how far it can)
    // (as the arm was last drawn, against the chest: another slap before it's home sets off from there)
    private readonly Dictionary<int, (Vector3 At, Quaternion Turn, hkQsTransformf Was)>? from;
    private Dictionary<int, (Vector3 At, Quaternion Turn, hkQsTransformf Was)>? posed;
    private Dictionary<int, hkQsTransformf>? setsOff;
    private int posedFrame = -100;
    internal float Turned { get; private set; }              // (the body with it, as last drawn: radians)
    private float turnMost = float.MaxValue;

    private SlapSwing(SlapKind kind, SlapSwing? previous) {
        this.kind = kind;
        from = previous?.posed;
    }

    internal bool CanContinue => posed != null && renderFrame - posedFrame <= 3;
    internal float UntilHit => kind.Takes - elapsed;

    /// <summary>Never twice the same: by the slap's own number, so a pair sees the same one.</summary>
    internal static SlapSwing For(ZoneKind zone, int id, SlapSwing? previous) {
        static float Own(int id, int n) { var h = (uint)id * 2654435761u ^ (uint)n * 2246822519u; h ^= h >> 15; h *= 3266489917u; h ^= h >> 13; return (h & 0xFFFF) / 32767.5f - 1; }
        var kind = SlapKindFor(zone);
        var slower = 1 + .08f * Own(id, 2);
        var takes = previous == null ? kind.Takes : kind.Speed < 4 ? SlapAgainLight : SlapAgainNormal;
        return new SlapSwing(kind with { Speed = kind.Speed * (1 + .08f * Own(id, 1)), Takes = takes * slower, Round = kind.Round + 4 * Own(id, 3) }, previous);
    }

    /// <summary>Each joint back from the arm on the spot, as APE turns it: before the hit, or after it. How fast each one goes is learned once, from the
    /// first arm that's posed for it - in metres of the arm it was worked out with. The moves are for the upper arm, the forearm and the hand (0, 1, 2).</summary>
    /// <returns>How many there are: none for an arm that can't be read.</returns>
    internal int Moves(in ArmTurns arm, int side, Vector3 palmAt, Vector3 fingers, Vector3 palm, Vector3 outward, bool hit, Span<ReachMove> moves) {
        if(!strike.Found) strike = ArmPlacer.Strike(arm, palmAt, fingers, palm, outward, kind.Speed, SlapElbow, SlapWrist);
        var (kick, off) = hit ? Since() : default;
        return ArmPlacer.StrikeMoves(strike, arm, hit ? default : Before().Travel, off, moves, side: side == 0 ? MotionSide.Left : MotionSide.Right, kick: kick, normal: outward);
    }

    /// <summary>So long before the hit: how far back the wrist, the elbow and the upper arm are (seconds, of the speed each has at the hit), how far
    /// round the arm comes from (radians), and how far the body's turned away (radians).</summary>
    internal (Vector4 Travel, float Body) Before() {
        var t = MathF.Max(0, UntilHit);
        var s = MathF.Min(t / kind.Strike, 1);
        var wrist = t * MathF.Exp(-(t / .064f) * (t / .064f));
        var elbow = kind.Strike * (1 - MathF.Pow(1 - s, 5)) / 5;
        var upper = kind.Strike * (s - .325f * s * s - .1167f * s * s * s);
        var round = kind.Round * D * 1.25f * (1 - MathF.Exp(-(t / .08f) * (t / .08f)));
        return (new(wrist, elbow, upper, round), kind.Turn * D * SmoothStep(Math.Clamp(t / .20f, 0, 1)));
    }

    /// <summary>How far the body goes with it this frame, of the <paramref name="by"/> it would with that hand alone. The other hand there too: no
    /// further than it is by then, and back as the swing takes it - gone by the hit, never at once. Nor does it begin once that hand's gone again.</summary>
    internal float Turn(float by, bool alone) {
        if(!alone) turnMost = MathF.Min(turnMost, Turned);
        return Turned = MathF.Min(by, turnMost);
    }

    /// <summary>So long after it: the wrist kicked back (radians), the hand off the skin (metres).</summary>
    private (float Kick, float Off) Since() {
        var z = MathF.Max(0, after - kind.Stays * .5f);
        return (kind.Kick * D * (z / .035f) * MathF.Exp(1 - z / .035f), .012f * kind.Speed * (1 - MathF.Exp(-MathF.Max(0, after - kind.Stays) / .05f)));
    }

    internal (float Weight, bool Lands) Step(float dt, bool hit) {
        if(hit) {
            // (on its way home: eased where it's used, as any hand let go of)
            after += dt;
            return (1 - Math.Clamp((after - kind.Stays) / kind.Back, 0, 1), false);
        }
        elapsed += dt;
        if(elapsed < kind.Takes) return (SmoothStep(Math.Clamp(elapsed / (kind.Takes - .07f), 0, 1)), false);
        // Draw the hit exactly once even when the frame went past it.
        (elapsed, after) = (kind.Takes, 0);
        return (1, true);
    }

    /// <summary>The fingers: loose and a little bent, straight on the hit, bent the other way for a moment, loose again (degrees).</summary>
    internal float Fingers(bool hit) => !hit ? 20 * SmoothStep(Math.Clamp(UntilHit / .09f, 0, 1)) : after < .04f ? -7 * MathF.Sin(MathF.PI * after / .04f) : 14 * SmoothStep(Math.Clamp((after - .04f) / .2f, 0, 1));

    /// <summary>The arm as it's drawn now, against the chest.</summary>
    internal unsafe void SlapNote(Body body, hkaPose* pose, int[] tree) {
        if(!Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var turn)) return;
        var back = Quaternion.Inverse(turn);
        posed ??= new();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) posed[index] = (Vector3.Transform(ToVector(bone->Translation) - chest, back), Quaternion.Normalize(back * TurnOf(*bone)), *bone);
        }
        posedFrame = renderFrame;
    }

    /// <summary>...and as it would be on the chest as that is now: the same dictionary each time.</summary>
    internal unsafe Dictionary<int, hkQsTransformf>? SlapFrom(Body body, hkaPose* pose) {
        if(from == null || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var turn)) return null;
        var there = setsOff ??= new(from.Count);
        there.Clear();
        foreach(var (index, (at, way, was)) in from) {
            var bone = was;
            var (p, q) = (chest + Vector3.Transform(at, turn), Quaternion.Normalize(turn * way));
            (bone.Translation.X, bone.Translation.Y, bone.Translation.Z) = (p.X, p.Y, p.Z);
            (bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W) = (q.X, q.Y, q.Z, q.W);
            there[index] = bone;
        }
        return there;
    }
}

internal sealed unsafe partial class HandPoser {
    private const float SlapArmLength = .4604f;                              // (the arm it was worked out with, metres)

    /// <summary>A slap's time on. True: this frame's the hit - drawn just there, whatever the frame rate.</summary>
    internal static bool SlapStep(HandHold hold, float dt) {
        var swing = hold.Strike.Swing ?? hold.Strike.StartSwing(hold.Zone, hold.Side);
        var (weight, lands) = swing.Step(dt, hold.Strike.SlapHit);
        hold.Weight = weight;
        if(lands) hold.LetGo(HandRelease.SlapLanded);
        return lands;
    }

    /// <summary>A new slap with that hand, its last one hardly over: on from where the arm is.</summary>
    internal static void SlapAfter(HandHold hold, HandHold? before) {
        if(before is not { Slap: true, Strike.Swing: { CanContinue: true } last } || before.Weight < .05f) return;
        hold.Strike.StartSwing(hold.Zone, hold.Side, last);
    }

    /// <summary>(The arm posed on the spot) each joint swung back from there. Returns how far the body's turned away with it.</summary>
    private float SwingSlap(Body body, hkaPose* pose, int side, SlapSwing swing, bool hit, Vector3 outward, Quaternion heading, HashSet<int> touched) {
        var s = SideName[side];
        ReadOnlySpan<int> arm = [BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), BoneIndex(body, pose, Sided.Bone("j_te_", s))];
        if(!Read(pose, arm[0], out var shoulder, out var upper) || !Read(pose, arm[1], out var elbow, out var fore) || !Read(pose, arm[2], out var wrist, out var hand) ||
           !PalmNormal(body, pose, side, out var palm, out var fingers, out var palmAt)) return 0;
        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if(!(length > .01f)) return 0;
        // (any body: as the arm it was worked out with, so much bigger or smaller)
        var size = SlapArmLength / length;
        fingers = SafeNormal(fingers, Vector3.UnitY);
        palm = SafeNormal(palm - fingers * Vector3.Dot(palm, fingers), Vector3.UnitZ);
        Span<ReachMove> moves = stackalloc ReachMove[3];
        var many = swing.Moves(new ArmTurns(heading, shoulder * size, upper, elbow * size, fore, wrist * size, hand), side, palmAt * size, fingers, palm, outward, hit, moves);
        var bend = swing.Fingers(hit);
        foreach(var finger in Fingers) Curl(body, pose, Sided.Finger(finger, s), palm, bend, touched);
        foreach(ref readonly var move in moves[..many])
            if(Read(pose, arm[move.Bone], out var at, out _)) RotateSubtree(body, pose, arm[move.Bone], at, move.Rotation, touched);
        return hit ? 0 : swing.Before().Body;
    }
}
