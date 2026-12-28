using System;
using System.Numerics;

namespace GrabbySlappy;

// Someone else passing out, as it's seen here. They say how it is now and then, and a moment late: shown as said, they were half way down the
// moment it was heard, and gone from the floor as soon as they'd said they're up. So it's played here from its beginning, a little faster till
// it's level with theirs, and to its end.
internal static class RpOutShown {
    private const float Hurry = 1.45f, Along = 1.2f;     // (so much faster at most; for each second behind)
    internal const float Over = .45f;                    // (seconds: from one way of lying, going, getting up to another that doesn't follow from it)

    /// <summary>How far into it, this frame later.</summary>
    internal static float Played(float now, float dt, float theirs) => now + dt * Math.Clamp(1 + (theirs - now) * Along, theirs < now ? .75f : 1, Hurry);

    /// <summary>What's shown next. stage: 0 not at all, 1 going down, 2 lying there, 3 getting up. said, age: what they say, and for how long. (late: they've
    /// only just come into sight, lying there - then they lie)</summary>
    internal static (int Stage, float Played) Step(int stage, float played, float dt, int said, float age, float falls, float rises, bool late) {
        switch(stage) {
            case 0:
                if(said == 0 || said == 3) return (0, 0);
                return late && (said == 2 || age > 1.5f) ? said == 2 ? (2, age) : (1, MathF.Min(age, falls)) : (1, 0);
            case 1:
                // (called off on the way down - a fight, a duty: up again from there)
                if(said is 0 or 3 && played < falls * .5f) return (3, 0);
                played = Played(played, dt, said == 1 ? age : falls + 9);
                return played >= falls ? (2, 0) : (1, played);
            case 2:
                return said is 0 or 3 ? (3, 0) : (2, played + dt);
            default:
                if(said is 1 or 2) return (1, 0);
                played = Played(played, dt, said == 3 ? age : rises + 9);
                return played >= rises ? (0, 0) : (3, played);
        }
    }
}
