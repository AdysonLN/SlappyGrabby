using System.Numerics;

namespace GrabbySlappy;

/// <summary>A part's circle this frame.</summary>
internal readonly record struct Target(nint Actor, int Zone, Vector3 Centre, Vector2 Screen, float Pixels,
    Vector3 Outward, Vector3 SpinAxis, float Size, Quaternion RootRotation, Vector3 RootScale,
    Vector3 SlapWay,    // model space: which way a slap pushes it (zero: away from the camera)
    Vector3 BodyUp,     // model space: the body's up (for the penis's up / down limits)
    float Along = float.NaN,   // an ear / the tail: how far along it this circle is (0 base .. 1 tip) - a hand holds it there
    float Lever = 0,           // an ear / the tail: how far out from its base (model units) - a pull there turns it that much
    string? Lock = null);      // hair: which lock (its tip bone) - the one taken when this is pressed
