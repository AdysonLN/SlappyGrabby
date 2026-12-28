using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where the floor was swept a while ago (SweepCum.cs). Swept on in one place it's one spot, remembered from the last time on: it was a new
/// one four times a second, and the first were forgotten after eight seconds. No game in here (tests/Fluids).</summary>
internal sealed class SweptSpots(float reach, double remembered, int most = 64) {
    private const float SamePlace = 0.05f;   // (m)
    private readonly List<(Vector3 At, double Until)> spots = new();   // (the one swept longest ago first)
    internal int Count => spots.Count;

    internal void Add(Vector3 at, double now) {
        spots.RemoveAll(s => now >= s.Until);
        // (moved on bit by bit: a new spot every so often, not the first one drawn along)
        var here = spots.FindIndex(s => Vector3.Distance(s.At, at) <= SamePlace);
        if(here >= 0) (at, _) = spots[here];
        if(here >= 0) spots.RemoveAt(here);
        else if(spots.Count >= most) spots.RemoveAt(0);
        spots.Add((at, now + remembered));
    }

    internal bool Here(Vector3 at, double now) =>
        spots.Exists(s => now < s.Until && new Vector2(s.At.X - at.X, s.At.Z - at.Z).Length() <= reach && MathF.Abs(s.At.Y - at.Y) < 1.5f);
}
