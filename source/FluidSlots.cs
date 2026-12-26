using System;

namespace GrabbySlappy;

/// <summary>Which number each liquid's stand-in has: the "leashed" half of its key, not a character's address. What isn't a
/// liquid has others: the phone 1, the test toy 2, the selfie stick 3, the remote's toys 50 to 53, the hands' 56 and 57, props from 100 on.</summary>
internal static class FluidSlots {
    internal const nint Drip = 7;                                                   // (out of a tip or a hole)
    internal static readonly nint[] Shots = { 8, 9 };                               // (your own live shots, ropes with them: the second only if more is out than one holds - StandInBones.cs)
    internal static readonly nint[] Kept = { 20, 21, 22, 23, 24, 25 };              // (what stays, on bodies and the floor: the same model)
    internal static readonly nint[] FloodStreams = { 34, 35 };                      // (6 tubes to one)
    internal const nint FloodPool = 36, StringDrip = 37, PullRope = 38;
    internal static readonly nint[] OthersShots = { 39, 40, 41, 42, 43, 44 };       // (everybody else's live shots, a look on some of its own)
    internal const nint Squirt = 45, Milk = 46, Drool = 47;

    /// <summary>The kept cum's - and the flood's and the strings', which lie there with it.</summary>
    internal static bool Lying(nint slot) => In(Kept, slot) || In(FloodStreams, slot) || slot is FloodPool or StringDrip;

    /// <summary>A liquid's, whichever.</summary>
    internal static bool Any(nint slot) => Lying(slot) || In(Shots, slot) || In(OthersShots, slot) || slot is Drip or PullRope or Squirt or Milk or Drool;

    private static bool In(nint[] some, nint slot) => Array.IndexOf(some, slot) >= 0;
}
