using System;
using System.Numerics;

namespace GrabbySlappy;

// A two-handed sign (a heart, a diamond...) moved with Ctrl: both hands as one thing - carried the same way, turned round the
// spot between them - so the sign stays the sign. Without Ctrl each hand's moved on its own, as any.
public sealed partial class Plugin {
    /// <summary>A sign's hand before its edit (the body's frame, metres): what its edit turns it round - the wrist, or what the
    /// sign touches -, the wrist off that, how far its animation has it off its place; its shoulder; its arm's length and how
    /// much of that it reaches; the turn the sign comes with.</summary>
    internal readonly record struct PairHand(Vector3 Round, Vector3 Wrist, Vector3 Moving, Vector3 Shoulder, float Length, float Most, Quaternion Usual) {
        /// <summary>How far the edit's turn alone takes the wrist: round what it touches, and its animation turned with it.</summary>
        public Vector3 Turned(Quaternion turn) {
            var own = Quaternion.Normalize(turn * Quaternion.Inverse(Usual));
            return Vector3.Transform(Wrist, turn) - Wrist + Vector3.Transform(Moving, own) - Moving;
        }

        public Vector3 At(SignEditData e) => Round + Wrist + Turned(e.Turn) + e.Move * Length;

        public SignEditData Put(Vector3 at, Quaternion turn, SignEditData e) => e with { Turn = turn, Move = (at - Round - Wrist - Turned(turn)) / Length };
    }

    /// <summary>Both hands of a sign carried and turned as one. An arm at its end stops the two of them - neither's left behind.</summary>
    internal static (SignEditData A, SignEditData B) MoveTogether(PairHand a, PairHand b, SignEditData ea, SignEditData eb, Vector3 move, Quaternion turn) {
        Vector3 atA = a.At(ea), atB = b.At(eb), middle = (atA + atB) / 2;
        atA = middle + move + Vector3.Transform(atA - middle, turn);
        atB = middle + move + Vector3.Transform(atB - middle, turn);
        for(var i = 0; i < 12; i++) {
            var back = Short(a, atA);
            atA += back; atB += back;
            var other = Short(b, atB);
            atA += other; atB += other;
            if(back == Vector3.Zero && other == Vector3.Zero) break;
        }
        return (a.Put(atA, Quaternion.Normalize(turn * ea.Turn), ea), b.Put(atB, Quaternion.Normalize(turn * eb.Turn), eb));

        // (how far a wrist's to come back to be in its arm's reach)
        static Vector3 Short(PairHand h, Vector3 at) {
            var off = at - h.Shoulder;
            var most = h.Most * h.Length;
            return off.Length() <= most + 1e-5f ? Vector3.Zero : Vector3.Normalize(off) * most - off;
        }
    }

    /// <summary>Ctrl on a two-handed sign's hand. <paramref name="move"/> (metres), <paramref name="turn"/>: the body's frame.
    /// False: not one, or its other hand isn't up.</summary>
    private bool DragPair(nint who, SignArm arm, SignEditData edit, Vector3 move, Quaternion turn, bool first) {
        if(!PairedSign(arm.Choice.Kind) || !signArms.TryGetValue((who, 1 - arm.Side), out var other) || other.Choice.Kind != arm.Choice.Kind ||
           renderFrame - other.GizmoFrame > 3 || arm.Pair.Length < .01f || other.Pair.Length < .01f) return false;
        var theirs = SignEditOf(who, other) ?? SignEditData.None;
        if(first) theirs = theirs with { Move = other.Placed.Taken(theirs.Move) };
        theirs = theirs with { Elbow = other.Placed.Usual.Elbow };
        var (mine, its) = MoveTogether(arm.Pair, other.Pair, edit, theirs, move, turn);
        SetSignEdit(arm.Choice.Kind, arm.Side, mine, false);
        SetSignEdit(arm.Choice.Kind, other.Side, its, false);
        return true;
    }
}
