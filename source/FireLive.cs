using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>One that's there, as it goes here.</summary>
internal sealed class FireLive {
    public bool Was, New;                              // (lit, last time; a pair's: they've said it's just been lit)
    public float HeardTo;                              // (as of when there's been something to hear)
    public Vector3 Right = Vector3.UnitX, Tip, Moved, Mark;  // (which way a heart's right is: as you look at it. A sparkler's end, how fast that goes, where its light was left last)
    public bool Had;
    public float Strong, Smokes, Spent;                // (Spent: empty for so long, and nobody's at it)
    public long Lit;                                   // (which time it's been lit this is)
    public readonly List<(Vector3 At, float Age, float Life)> Trail = new();
}
