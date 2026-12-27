using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

/// <summary>The skin round one hand, as drawn now, in the hand's owner's model space: what its palm is laid on and its fingers close onto.
/// Each hand being posed has its own (HandSolve), kept from frame to frame: a frame in which the skin can't be read goes by where it last was.</summary>
internal sealed class Contact {
    private const int Capacity = 512;   // (both landings thin the skin to about 450 points)
    private readonly List<Vector3> points = new(Capacity), facings = new(Capacity);
    private readonly int[] cells = new int[2 * Capacity];
    private HandHold? of;

    /// <summary>The hand's on this skin: its fingers close onto it. False: it holds something else, or nothing.</summary>
    public bool Touching { get; private set; }
    public ReadOnlySpan<Vector3> Points => CollectionsMarshal.AsSpan(points);
    public ReadOnlySpan<Vector3> Facings => CollectionsMarshal.AsSpan(facings);

    /// <summary>The next hand to be posed: on nothing yet. What another hold left here is gone.</summary>
    public void Begin(HandHold hold) {
        Touching = false;
        if(of == hold) return;
        of = hold;
        Clear();
    }
    public void Touch() => Touching = true;

    public void Clear() {
        points.Clear();
        facings.Clear();
    }
    public void Add(Vector3 at, Vector3 facing) {
        points.Add(at);
        facings.Add(facing);
    }

    /// <summary>Index the skin once for all five fingers. Finish the trials before changing the points.</summary>
    public Ape.Posing.HandPatch Patch() => new(Points, Facings, signedWithin: 0.04f, scratch: cells);

    /// <summary>Which way the skin faces and curves on this side of a fold.</summary>
    public bool Around(Vector3 spot, Vector3 outward, float radius, out Vector3 facing, out Vector3 roundWay, out float roundness) =>
        HandSeat.Principal(Points, Facings, spot, outward, radius, out facing, out roundWay, out roundness);
}
