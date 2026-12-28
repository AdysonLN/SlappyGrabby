using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace GrabbySlappy;

// What a natural arm is, for a hand on your own body: how near an arm is to one of the game's own (ArmComfortData.cs, a few dozen
// typical arms out of its emotes). The elbow and the fingers' way are picked together by it (ElbowSwing.cs), next to what the
// joints can do and the body in the way. Before it only the far ends were priced - a wrist past its range, an elbow behind the
// back - and anything in between was as good as anything else: a hand on your other arm came down on it from above, the elbow
// up at the shoulder and the forearm across your throat.
public sealed partial class Plugin {
    private const float ArmComfortSoft = 0.2f;   // (how gently one typical arm gives way to the next)

    /// <summary>How far an arm is from the game's own (0: one of them; an elbow 45 degrees off is about 0.8, 90 about 3): the
    /// upper arm's and the forearm's way, the fingers' and the palm's facing, in the chest's frame at rest, the right arm's
    /// mirrored.</summary>
    private static float ArmUncomfort(Vector3 upper, Vector3 fore, Vector3 fingers, Vector3 palm) {
        var hinge = Vector3.Cross(upper, fore);
        var bent = hinge.Length();
        hinge = bent > 1e-4f ? hinge / bent : Vector3.UnitY;   // (straight: no hinge to go by)
        var across = Vector3.Cross(fore, hinge);
        Vector4 a = new(upper, fore.X),
            b = new Vector4(fore.Y, fore.Z, Vector3.Dot(fingers, fore) * ArmComfortHand, Vector3.Dot(fingers, hinge) * ArmComfortHand),
            c = new Vector4(Vector3.Dot(fingers, across), Vector3.Dot(palm, fore), Vector3.Dot(palm, hinge), Vector3.Dot(palm, across)) * ArmComfortHand;
        var arms = ArmComfortArms;
        var near = 0f;
        for(var k = 0; k + 11 < arms.Length; k += 12) {
            var d = Vector4.DistanceSquared(a, Unsafe.As<float, Vector4>(ref arms[k])) + Vector4.DistanceSquared(b, Unsafe.As<float, Vector4>(ref arms[k + 4])) +
                Vector4.DistanceSquared(c, Unsafe.As<float, Vector4>(ref arms[k + 8]));
            var n = 1 / (d + ArmComfortSoft);
            n *= n;
            near += n * n;
        }
        return MathF.Max(0, 1 / MathF.Sqrt(MathF.Sqrt(near)) - ArmComfortSoft);
    }
}
