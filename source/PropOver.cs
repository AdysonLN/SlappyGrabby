using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>A prop on its way from where it was - in a hand, between the lips - to where it is now. (The way over itself: PropWay, RpEven.cs.)</summary>
internal static class PropOver {
    /// <summary>The place it left, gone along with whoever had it there: from where they stood then to where they stand now.
    /// (Left where it was in the world, a cigarette lit on the walk trailed behind on its way to the lips.)</summary>
    internal static (Vector3 At, Quaternion Turn) Along(Vector3 at, Quaternion turn, (Vector3 At, Quaternion Turn) stood, (Vector3 At, Quaternion Turn) stands) {
        var by = Quaternion.Normalize(stands.Turn * Quaternion.Inverse(stood.Turn));
        return (stands.At + Vector3.Transform(at - stood.At, by), Quaternion.Normalize(by * turn));
    }
}
