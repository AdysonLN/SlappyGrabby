using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>An arm as posed (model space), and its elbow's way off the line from the shoulder to the wrist (the chest's frame).
/// How far the elbow's swung by hand (radians, outward) and how far in and out it could be - an arm that's held to that.</summary>
internal readonly record struct ArmJoints(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Way, int Frame, float Swing, Vector2? Room);

/// <summary>An elbow, or a spot on the forearm, dragged with the mouse: round the line from the shoulder to the hand. Where it's asked to be is
/// kept here, by itself: the one that's drawn comes after it, and gone by that one, what was still to go was asked for again every frame - it went
/// far past, over to the other side and back. How far round that is, is APE's (ElbowSolver.Projected). In the model's axes, radians.
/// (Upstream's ElbowPulls, ElbowTake and ElbowPulled.) Held by tests/ElbowDrag.</summary>
internal sealed class ElbowPulls {
    private const float Rad = MathF.PI / 180;

    private ProjectedElbow drag;  // (degrees)
    private float angle;          // (the angle asked for, outward)
    private MotionSide side;
    private float along;          // (the spot taken: how far down the forearm from the elbow)
    private Vector2 off;          // (the mouse off that spot as it was taken)

    /// <summary>Taken hold of, as it's drawn. <paramref name="mouseOff"/>: the mouse off the spot that's taken.</summary>
    internal void Take(in ArmJoints arm, int side, float along, Vector2 mouseOff) {
        (angle, this.side, this.along, off) = (SwingWrap(arm.Swing), side == 0 ? MotionSide.Left : MotionSide.Right, along, mouseOff);
        drag = new() { Swing = angle / Rad };
    }

    /// <summary>Anything to do this frame: the mouse has moved, or it's still on its way over to where that is.</summary>
    internal bool Goes(bool moved) => moved || drag.Jumping;

    /// <summary>The arm went only as far as this, for what was asked last: on from there - else it had to be dragged all the way back first.</summary>
    internal void Kept(float at) {
        var was = drag.Swing;
        drag.Kept(at / Rad, side);
        if(drag.Swing != was) angle = SwingWrap(at);
    }

    /// <summary>The angle it's to have now, no further than the arm goes. <paramref name="eye"/>: the camera; <paramref name="scale"/>: the UI's.</summary>
    /// <param name="mouse">In the picture, from its top left.</param>
    /// <param name="toPicture">From the model's axes to clip space, and the picture's size.</param>
    internal float Pulled(in ArmJoints arm, Vector2 mouse, in (Matrix4x4 Clip, Vector2 Size) toPicture, Vector3? eye, float scale, float dt) {
        var was = drag.Swing;
        var room = arm.Room is { } most ? new ElbowRoom(most.X / Rad, most.Y / Rad) : new ElbowRoom(-180, 180);
        ElbowSolver.Projected(new ArmTurns { Shoulder = arm.Shoulder, Elbow = arm.Elbow, Wrist = arm.Wrist }, toPicture.Clip, toPicture.Size, mouse - off, eye, along, side, scale, dt,
            room, ref drag, arm.Room != null ? arm.Swing / Rad : null);
        // (to the bit what it was if it stayed: it's told to pairs as it changes)
        return drag.Swing == was ? angle : angle = drag.Swing * Rad;
    }
}
