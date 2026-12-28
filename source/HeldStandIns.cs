using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>The stand-ins somebody holds in this bone update: a leash, a phone and its stick. What isn't among them is hidden - but only once those it
/// belongs to have been gone through. Their part of the frame failed or is left out: it was only not reached, and stays as it is.
/// No game in here: tests/FrameSteps.</summary>
internal sealed class HeldStandIns {
    internal enum Whose { Leashes, Phones, Others }   // (the others' come after us in the frame, and show their own again)

    private readonly HashSet<nint> held = new();
    private bool leashes, phones;

    /// <summary>A new frame: nobody holds anything yet.</summary>
    internal void Begin() { held.Clear(); leashes = phones = false; }

    internal void Add(nint standIn) => held.Add(standIn);

    /// <summary>All of theirs that are held have been added.</summary>
    internal void Done(Whose whose) {
        if(whose == Whose.Leashes) leashes = true;
        else if(whose == Whose.Phones) phones = true;
    }

    internal bool Unheld(nint standIn, Whose whose) => !held.Contains(standIn) && whose switch { Whose.Leashes => leashes, Whose.Phones => phones, _ => true };
}