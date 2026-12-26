using System.Numerics;

namespace GrabbySlappy;

/// <summary>A body to be leant till its mouth is on a spot: what's wanted of it this frame. In the world, where not said otherwise.</summary>
/// <param name="At">The spot for the lips.</param>
/// <param name="Facing">Which way the skin there faces. Zero: not known.</param>
/// <param name="W">How far into it, 0..1.</param>
/// <param name="Tilt">The head turned about on the spot, degrees: rolled to a side, nodded.</param>
/// <param name="Amount">How much of what each joint may bend this one's given: the one who's kissed leans in less.</param>
/// <param name="Legs">The legs may take them there too: bent, or down on the knees.</param>
/// <param name="Tiptoe">...or up on tiptoes: the shorter of two, mouth to mouth.</param>
/// <param name="Lick">A lick: the knees spread and slide in, the body leant in a shape of its own - the back bowed, the neck and the head bent back.</param>
/// <param name="LegsAt">Where the legs go by, if not the lips' spot: a head's nod, a bob's stroke move that, not the legs.</param>
/// <param name="Paced">A lick, a bob knelt down to it: no further on than the knees are down.</param>
/// <param name="Stroke">A bob: how far this moment of it takes the lips off its middle.</param>
/// <param name="Nod">A lick: how far its nod moves the lips off the spot.</param>
/// <param name="Sway">...and how far its body rocks with it, degrees: + drawn back at the top of a lick, - in at the bottom.</param>
/// <param name="Fresh">...and it's eased in again from nothing: its reach for her eased in again from none.</param>
internal readonly record struct Lean(Vector3 At, Vector3 Facing, float W, Vector2 Tilt = default, float Amount = 1, bool Legs = false, bool Tiptoe = false,
    bool Lick = false, Vector3? LegsAt = null, bool Paced = false, Vector3 Stroke = default, Vector3 Nod = default, float Sway = 0, bool Fresh = false);
