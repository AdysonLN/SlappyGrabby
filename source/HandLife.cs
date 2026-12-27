using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>The little a hand held up moves by itself: it sways, it's behind when the body moves, it goes a little with what the
/// animation does. By the time and what it is: a pair sees the same.</summary>
internal sealed class HandLife {
    private PropLife? life;
    private SignEditData was;
    private float still = 1;

    /// <summary>How much further it is, in arm lengths, and turned (the chest's frame). <paramref name="both"/>: a two-handed sign -
    /// both hands just the same, from the middle of the chest.</summary>
    public (Vector3 Move, Quaternion Turn) Step(float dt, float much, uint seed, SignEditData edit, Vector3 at, Quaternion chest, Vector3 animated, float outward, bool both, double time) {
        // (being moved by its handle: it holds still for that)
        still = edit != was ? 0 : MathF.Min(1, still + dt / .35f);
        was = edit;
        life ??= new PropLife(seed, PropLife.Kind.Other);
        life.Much = much;
        life.Calm = still < 1 || much <= 0;
        if(both) outward = 1;
        life.Step(dt, new PropLife.Body(at, chest, both ? Vector3.Zero : PlacedHands.OwnSide(animated, outward), time, 0, outward));
        var (move, spin) = life.Loose();
        // (a turn's mirrored the other way about)
        if(outward < 0) (move, spin) = (PlacedHands.OwnSide(move, outward), new Vector3(spin.X, -spin.Y, -spin.Z));
        var angle = spin.Length();
        return (move / HandPlace.Arm, angle < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(spin / angle, angle));
    }
}
