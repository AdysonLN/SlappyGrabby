using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>A hand's fingers put in a shape: a sign's, the hand's on the phone, one round a prop. Used by name alone (Globals.cs).</summary>
internal static class FingerShape {
    // (each sign: for these joints in turn, the joint's way and its "across" way in the hand's frame - a right hand's)
    internal static readonly string[] SignJoints = {
        "j_oya_a", "j_oya_b", "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c",
        "j_kusu_a", "j_kusu_b", "iv_kusu_c", "j_ko_a", "j_ko_b", "iv_ko_c",
    };

    private static readonly (HandFinger Finger, int Joint)[] SignBones = Array.ConvertAll(SignJoints, FingerBones.Of);

    /// <summary>Each finger joint turned so it points (and rolls) the way the shape has it, in the hand's frame: the fingers' way
    /// (<paramref name="f"/>), the palm's (<paramref name="n"/>) and across.</summary>
    internal static void PutFingers(Body body, PoseView pose, int side, float[] shape, Vector3 f, Vector3 n, Vector3 sAxis, HashSet<int> touched) {
        if(shape.Length < SignJoints.Length * 6 || FingersOf(body, pose, side) is not { } hand) return;
        var mirror = side == 0 ? -1f : 1f;   // (the shapes are a right hand's)
        Vector3 InHand(int o) => SafeNormal(f * shape[o] + n * shape[o + 1] + sAxis * (shape[o + 2] * mirror), f);
        hand.Clear();
        for(var j = 0; j < SignBones.Length; j++)
            if(hand.Bone(SignBones[j]) is >= 0 and var bone) (hand.Ways[bone], hand.Rolls[bone]) = (InHand(j * 6), InHand(j * 6 + 3));
        hand.Aim(body, pose, touched);
    }

    /// <summary>A hand's fingers for APE, as they're posed now. Null: a skeleton first seen this frame (its fingers wait for it as its arms do:
    /// Rig.PrepareArms), or a hand APE can't make out.</summary>
    internal static FingerBones? FingersOf(Body body, PoseView pose, int side) {
        BoneNames(body, pose);
        if(body.Rig?.PlacedArms is not { } arms) {
            body.AskForArms();
            return null;
        }
        return body.Rig.FingersOn(side, arms.Pose) is { } hand && hand.Read(pose) ? hand : null;
    }
}

/// <summary>One hand's finger bones on one skeleton: what APE's hand solvers are asked with (Ape/docs/posing.md, "Setting finger joints"), and what
/// they answer put on the pose. All of it model space, by bone number. A rig has one for each hand: what's in it is of the hand read last.</summary>
internal sealed class FingerBones {
    internal readonly HandRig Hand;
    /// <summary>The wrist, the fingers' joints and what they hang on, as read last. Nothing else is filled in.</summary>
    internal readonly MotionTransform[] Now;
    /// <summary>Where each joint is to point, and the way across the knuckles there (Aim) or its pad's (AimPads). Zero: left as it is.</summary>
    internal readonly Vector3[] Ways, Rolls;
    internal readonly Quaternion[] Turns;   // (Turn, TurnLocal. Default: left as it is)
    private readonly MotionTransform[] rest;
    private readonly int[] read, joints = new int[15];
    private readonly ReachMove[] moves = new ReachMove[15];

    internal FingerBones(PoseRig pose, HandRig hand) {
        Hand = hand;
        rest = pose.RestModel();
        Now = new MotionTransform[rest.Length];
        (Ways, Rolls, Turns) = (new Vector3[rest.Length], new Vector3[rest.Length], new Quaternion[rest.Length]);
        read = hand.Chains.SelectMany(c => c.Bones.Append(pose.Bones[c.Bones[0]].Parent)).Append(hand.Wrist).Where(b => b >= 0).Distinct().ToArray();
        Array.Fill(joints, -1);
        foreach(var chain in hand.Chains) for(var i = 0; i < chain.Bones.Length; i++) joints[(int)chain.Finger * 3 + i] = chain.Bones[i];
    }

    /// <summary>Which finger and joint a bone without its side is: "iv_naka_c" is the middle one's last.</summary>
    internal static (HandFinger Finger, int Joint) Of(string name) {
        var finger = name.IndexOf('_') + 1;
        return (name[finger] switch { 'o' => HandFinger.Thumb, 'h' => HandFinger.Index, 'n' => HandFinger.Middle, _ => name[finger + 1] == 'u' ? HandFinger.Ring : HandFinger.Little }, name[^1] - 'a');
    }

    /// <summary>A joint's bone, -1: the hand hasn't got it.</summary>
    internal int Bone((HandFinger Finger, int Joint) of) => joints[(int)of.Finger * 3 + of.Joint];

    internal bool Read(PoseView pose) {
        foreach(var bone in read) {
            if(!Skeletons.Read(pose, bone, out var at, out var turn)) return false;
            Now[bone] = new(at, turn, Vector3.One);
        }
        return true;
    }

    /// <summary>Nothing asked of any joint.</summary>
    internal void Clear() {
        Array.Clear(Ways);
        Array.Clear(Rolls);
        Array.Clear(Turns);
    }

    internal void Aim(Body body, PoseView pose, HashSet<int> touched) => Put(body, pose, moves.AsSpan(0, HandShapes.Apply(Hand, Now, Ways, Rolls, moves)), touched);
    internal void AimPads(Body body, PoseView pose, HashSet<int> touched) => Put(body, pose, moves.AsSpan(0, HandShapes.ApplyPads(Hand, Now, Ways, Rolls, moves)), touched);
    /// <summary>Turns from the skeleton's rest, relative to the hand: how the examples are kept.</summary>
    internal void Turn(Body body, PoseView pose, HashSet<int> touched) => Put(body, pose, moves.AsSpan(0, HandShapes.ApplyTurns(Hand, rest, Now, Turns, moves)), touched);
    /// <summary>Each joint's own turn under the one before it.</summary>
    internal void TurnLocal(Body body, PoseView pose, HashSet<int> touched) => Put(body, pose, moves.AsSpan(0, HandShapes.ApplyLocal(Hand, Now, Turns, moves)), touched);

    /// <summary>What APE gave, parents first: each joint turns where the ones before have left it.</summary>
    internal static void Put(Body body, PoseView pose, ReadOnlySpan<ReachMove> moves, HashSet<int> touched) {
        foreach(ref readonly var move in moves)
            if(Skeletons.Read(pose, move.Bone, out var at, out _)) RotateSubtree(body, pose, move.Bone, at, move.Rotation, touched);
    }
}

internal sealed partial class Rig {
    private readonly (FingerBones? Hand, bool Known)[] fingers = new (FingerBones?, bool)[2];

    internal FingerBones? FingersOn(int side, PoseRig pose) {
        ref var hand = ref fingers[side];
        if(!hand.Known) hand = (HandRig.For(pose, side == 0 ? MotionSide.Left : MotionSide.Right) is { } rig ? new(pose, rig) : null, true);
        return hand.Hand;
    }
}
