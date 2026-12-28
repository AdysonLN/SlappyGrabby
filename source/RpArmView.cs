using System.Numerics;

namespace GrabbySlappy;

/// <summary>The arm as it was when asked for. The hand's form is kept until there's a new one.</summary>
internal readonly record struct RpArmView(float Weight, float Length, float HandLength, float WorldScale, Vector3 Shoulder, Quaternion Heading,
    Vector3 MidShoulder, ArmJoints Joints, Vector3 GizmoAt, Vector3 ShoulderWorld, Quaternion FrameWorld, Vector3 WristWorld, Vector3 FingersWorld,
    Vector3 PalmWorld, Vector3 NaturalFingers, Vector3 NaturalPalm, RpHandForm? Form, string Type);
