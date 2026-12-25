using System;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal static float WrapPi(float a) {
        // (no loops: a huge number (a pair's bad data) can't be brought in by subtracting turns - it would never end)
        if(!float.IsFinite(a)) return 0;
        return MathF.IEEERemainder(a, 2 * MathF.PI);
    }
}
