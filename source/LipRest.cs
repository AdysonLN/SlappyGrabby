using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a face has its lips by its own skeleton, at rest. (No game in here: tests/FaceBones.)</summary>
internal static class LipRest {
    // (a face with no lip bones at all: about where they are, off the head's joint - metres at size 1, y up, z ahead. As
    // measured on the game's own faces)
    internal const float Up = -.019f, Out = .052f;

    /// <summary>One lip bone off the head's joint, both as the face's skeleton rests: in the head's turned axes (y up, z ahead).</summary>
    internal static Vector3 Off(Vector3 headAt, Quaternion headTurn, Vector3 lipAt, Quaternion restHead) =>
        Vector3.Transform(lipAt - headAt, Quaternion.Normalize(restHead * Quaternion.Inverse(headTurn)));
}
