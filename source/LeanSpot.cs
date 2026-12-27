using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>What's under the mouse: a spot, its facing, and what's round it. Points: the world's.
/// Thick: it's a bar (a rail, a pole, the back of a chair), half that thick, along Along - and At its middle.</summary>
internal sealed record LeanSpot(Vector3 At, Vector3 Out, Vector3[] Points, Vector3[] Facing, float Thick = 0, Vector3 Along = default) { public bool Upright { get; init; } public Vector3 Seen { get; init; } = At; public float Keep { get; init; }
    public Vector3[] Real { get; init; } = Array.Empty<Vector3>();   // (what's seen of it, your own hand and what's behind that left out)
    public Vector3 Post { get; init; }                       // (too thick to go round, a lamp post, a trunk: the way that goes)
    public bool Wall => Thick <= 0 && MathF.Abs(Out.Y) <= .5f;
    public bool Pole => Thick > 0 && !Upright && MathF.Abs(Along.Y) > .6f || MathF.Abs(Post.Y) > .6f;
}
