using System.Numerics;

namespace GrabbySlappy;

/// <summary>How someone's liquids look and go: their spots, thickness, aim, power - yours from your settings, a pair's
/// as they sent them.</summary>
internal sealed class JetLook {
    public bool SquirtSet, MilkSet;
    public Vector3 SquirtSpot, MilkSpot;
    public float SquirtThick = 1f, MilkThick = 1f, SquirtAim, MilkAim, SquirtSide, MilkSide, SquirtPower = 1f, MilkPower = 1f;
}
