using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a hand's to lie, and how: worked out by whoever has it there - a surface, a game.</summary>
/// <param name="Type">What it's at: another one, and the arm starts from nothing.</param>
/// <param name="Arm">The arm it was worked out for (LeanPoses.LeanArm).</param>
/// <param name="On">The spot it's on, the world's.</param>
/// <param name="Wrist">Off the shoulder, metres, in the chest's frame, x to its own side. So are the ways of the fingers and the palm.</param>
/// <param name="Elbow">Which way that goes, the world's, off the root's turn. Null: as it comes.</param>
/// <param name="Quick">It's over there in no time.</param>
internal readonly record struct LaidHand(string Type, RpGripped Hold, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) Arm, Vector3 On,
    Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3? Elbow = null, bool Quick = false);
