using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Whose props nobody sees now: too far off, or off the screen. What they're doing goes on - it's where it should be when
/// they're back in sight - but no arm's posed for it, no finger, no drink's level, no smoke.</summary>
internal sealed class PropSight {
    private const float HandsWithin = 60;                  // (metres: what's in a hand, and the arm that has it)
    private readonly HashSet<nint> unseen = new(), were = new();

    internal bool Unseen(nint who) => unseen.Contains(who);

    internal void Look(HashSet<nint> owners) {
        // (further than hands are posed that hold nothing of these. Gone out of sight, they're back a little nearer)
        were.Clear(); were.UnionWith(unseen); unseen.Clear();
        foreach(var who in owners) if(FarFromCamera(who, were.Contains(who) ? HandsWithin * .94f : HandsWithin)) unseen.Add(who);
    }
}
